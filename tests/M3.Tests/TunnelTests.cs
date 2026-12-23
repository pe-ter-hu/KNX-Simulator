using System.Net;
using System.Net.Sockets;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Tunneling;
using Knx.Offline;
using Knx.ViewModels;

namespace M3.Tests;

internal static partial class Program
{
    private static UdpClient Local() => new(new IPEndPoint(IPAddress.Loopback, 0));
    private static int Port(UdpClient udp) => ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    private static Task<UdpReceiveResult> Next(UdpClient udp) => udp.ReceiveAsync().WaitAsync(Deadline);
    private static async Task Expect(UdpClient udp, byte[] expected)
    {
        byte[] actual = (await Next(udp)).Buffer;
        Check(actual.SequenceEqual(expected), $"预期 {Convert.ToHexString(expected)}，实收 {Convert.ToHexString(actual)}");
    }

    private static OnlineWorkspace StartTunnel(UdpClient control, int heartbeat = 60000, int ack = 1000)
    {
        var options = new LinkOptions(Transport.Tunneling, Loop.Choice.Id, "127.0.0.1", Port(control));
        var timing = new TunnelTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(heartbeat),
            TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(ack));
        var w = new OnlineWorkspace(new Factory(() => new TunnelingAdapter(options, timing, Resolve)), options,
            retryDelay: TimeSpan.FromMilliseconds(50));
        w.Connect();
        return w;
    }

    private static async Task<IPEndPoint> Accept(UdpClient control, UdpClient data)
    {
        var request = await Next(control);
        var remote = request.RemoteEndPoint;
        byte[] local = [8, 1, 127, 0, 0, 1, (byte)(remote.Port >> 8), (byte)remote.Port];
        Check(request.Buffer.SequenceEqual<byte>([6, 16, 2, 5, 0, 26, .. local, .. local, 4, 4, 2, 0]));
        int port = Port(data);
        byte[] answer = [6, 16, 2, 6, 0, 20, 17, 0, 8, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port, 4, 4, 17, 10];
        await control.SendAsync(answer, remote);
        return remote;
    }

    private static byte[] Incoming(byte sequence, byte[] link) =>
        [6, 16, 4, 32, 0, (byte)(10 + link.Length), 4, 17, sequence, 0, .. link];

    private static async Task Tunnel()
    {
        using var control = Local();
        using var data = Local();
        await using var w = StartTunnel(control);
        var client = await Accept(control, data);
        var s = await Ready(w);
        RecordBoth(w);
        var send = w.SendAsync(new(s, Service.组写, "1/2/3", "1.001", 1, 1));
        await Expect(data, Incoming(0, Write));
        Check(!(await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
        await control.SendAsync(Hex("06100421000A04110000"), client);
        await data.SendAsync(Hex("06100421000A04120000"), client);
        await data.SendAsync(Hex("06100421000A04110100"), client);
        await Until(() => w.Protocol.Errors == 3);
        Check(!send.IsCompleted);
        await data.SendAsync(Hex("06100421000A04110000"), client);
        Check(await send is { Submitted: true, ProtocolAck: true });
        await data.SendAsync(Incoming(4, Ind), client);
        await data.SendAsync(Hex("06100420001604110000"), client);
        await Until(() => w.Protocol.Errors == 5);
        async Task Deliver(byte seq, byte[] link)
        {
            await data.SendAsync(Incoming(seq, link), client);
            await Expect(data, [6, 16, 4, 33, 0, 10, 4, 17, seq, 0]);
        }
        await Deliver(0, Con);
        await Deliver(0, Con);
        await Deliver(1, Ind);
        await Deliver(2, Ind[..^1]);
        await Until(() => w.Bus.Count == 4);
        var bus = w.Bus.Visible();
        Check(w.Tx == 1 && w.Rx == 3 && w.Group.Count == 2 && w.ParseErrors == 1);
        Check(bus[0].Frame.Kind == FrameKind.Request && bus[1].Frame.LinkConfirmation.Value == true);
        Check(bus[2].Capture.Input.Bytes.SequenceEqual(Incoming(1, Ind)) && bus[2].Frame.ControlOffset == 12);
        Check(bus[2].Capture.T0 <= bus[2].Frame.T1 && bus[2].Capture.Frequency > 0);
        Check(bus[3].Frame.Repeated.Limited && bus[3].Frame.BusAck.State == Availability.接口未提供);
        w.Record(Knx.Diagnostics.MonitorKind.Group, false);
        w.Bus.Pause();
        for (int seq = 3; seq <= 256; seq++) await Deliver((byte)seq, Ind);
        await Until(() => w.Bus.Count == 258);
        Check(w.Bus.Visible().Count == 4 && w.Group.Count == 2 && w.Dropped == 0 && w.Rx == 257);
        await w.DisposeAsync();
        Check((await Next(control)).Buffer.AsSpan(0, 8).SequenceEqual(Hex("0610020900101100")));
        Check(w.Current == null && !w.Bus.Recording && w.Bus.Count == 258);
    }

    private static async Task TunnelReject()
    {
        using var control = Local();
        using var data = Local();
        await using (var denied = StartTunnel(control))
        {
            var request = await Next(control);
            await control.SendAsync(Hex("0610020600080024"), request.RemoteEndPoint);
            await Until(() => denied.Status.State == ConnectionState.故障);
            Check(denied.Status.Detail.Contains("0x24") && denied.Tx == 0);
        }
        await using var w = StartTunnel(control, ack: 180);
        var client = await Accept(control, data);
        var s = await Ready(w);
        var send = w.SendAsync(new(s, Service.组读, "1/2/3"));
        await Expect(data, Incoming(0, Read));
        await data.SendAsync(Hex("06100421000A04000000"), client);
        Check(await send is { Submitted: true, ProtocolAck: null });
        Check(!(await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
        await Until(() => w.Current == null);
        Check((await Next(control)).Buffer[3] == 9 && data.Available == 0);
        await Accept(control, data);
        var next = await Ready(w);
        Check(next != s && !((await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted));
        Check(w.Tx == 0 && data.Available == 0);
    }

    private static async Task Heartbeats()
    {
        using var control = Local();
        await using var w = StartTunnel(control, 120);
        var client = await Accept(control, control);
        var s = await Ready(w);
        for (int i = 0; i < 5; i++)
        {
            var request = await Next(control);
            Check(request.Buffer.AsSpan(0, 8).SequenceEqual(Hex("0610020700101100")));
            if (i < 2) await control.SendAsync(Hex("0610020800081100"), client);
            Check(w.Current == s && w.Rx == 0 && w.Tx == 0);
        }
        Check((await Next(control)).Buffer[3] == 9);
        await Accept(control, control);
        Check((await Ready(w)).SessionId != s.SessionId && w.Recoveries == 1 && w.LastFault.Contains("心跳"));
        await w.DisposeAsync();
        Check((await Next(control)).Buffer[3] == 9);
        await Task.Delay(180);
        Check(control.Available == 0 && w.Status.State == ConnectionState.未连接);
    }

    private static async Task PeerDisconnect()
    {
        using var control = Local();
        await using var w = StartTunnel(control);
        var client = await Accept(control, control);
        var old = await Ready(w);
        await control.SendAsync(Hex("061002090010110008017F0000010E57"), client);
        await Expect(control, Hex("0610020A00081100"));
        await Accept(control, control);
        Check((await Ready(w)).SessionId != old.SessionId);
    }

    private static async Task OfflineOnWire()
    {
        using var gateway = Local();
        using var data = Local();
        var options = new LinkOptions(Transport.Tunneling, Loop.Choice.Id, "127.0.0.1", Port(gateway));
        var timing = new TunnelTiming(Deadline, TimeSpan.FromMilliseconds(400), Deadline, Deadline);
        var factory = new Factory(() => new TunnelingAdapter(options, timing, Resolve));
        var offline = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(offline, _ => true, factory) { SourceIndex = 2 };
        try
        {
            shell.RefreshPorts.Execute(null);
            shell.SelectedPort = shell.Ports.Single();
            shell.Remote = "127.0.0.1";
            shell.UdpPort = options.Port.ToString();
            shell.Load.Execute(null);
            var old = await Accept(gateway, data);
            await Until(() => shell.State.Contains("在线就绪"));
            await data.SendAsync(Incoming(0, Ind), old);
            await Expect(data, Hex("06100421000A04110000"));
            shell.SourceIndex = 0;
            shell.Load.Execute(null);
            await shell.Pending.WaitAsync(Deadline);
            Check(offline.Current is { Origin: Origin.Offline, Mode: Mode.Link });
            Check((await Next(gateway)).Buffer.AsSpan(0, 8).SequenceEqual(Hex("0610020900101100")));
            // 重新独占绑定旧端口，证明客户端已释放。迟到的隧道报文只能到达观察端。
            using var witness = new UdpClient(old);
            await data.SendAsync(Incoming(1, Con), old);
            await Expect(witness, Incoming(1, Con));
            shell.Group.Record.Execute(null);
            shell.Fill.Execute(null);
            Check(shell.Group.Count == 12 && offline.Tx == 1);
            shell.SourceIndex = 1;
            shell.Load.Execute(null);
            await shell.Pending;
            shell.Bus.Record.Execute(null);
            shell.Fill.Execute(null);
            Check(shell.Exclusive && shell.Bus.Count == 4);
            shell.ExitExclusive.Execute(null);
            await Task.Delay(500);
            Check(factory.Opens == 1 && data.Available == 0 && gateway.Available == 0);
            Check(offline.Current is { Origin: Origin.Offline, Mode: Mode.Link } && offline.Received == 0);
        }
        finally { await shell.CloseAsync(); }
    }
}
