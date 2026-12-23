using System.Net;
using System.Net.Sockets;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Routing;

namespace M3.Tests;

internal static partial class Program
{
    private const string GroupAddress = "239.255.99.11";
    private static IPEndPoint Multicast(int port) => new(IPAddress.Parse(GroupAddress), port);
    private static int FreePort() { using var s = Local(); return Port(s); }
    private static UdpClient Listener(int port)
    {
        var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
        udp.JoinMulticastGroup(IPAddress.Parse(GroupAddress), IPAddress.Loopback);
        return udp;
    }

    private static async Task Inject(int port, byte[] raw)
    {
        using var sender = Local();
        sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Loopback.GetAddressBytes());
        sender.MulticastLoopback = true;
        await sender.SendAsync(raw, Multicast(port));
    }

    private static async Task Route()
    {
        int port = FreePort();
        var config = new LinkOptions(Transport.Routing, Loop.Choice.Id, GroupAddress, port, 0x110A);
        var route = new RoutingAdapter(config, Resolve);
        await using var w = new OnlineWorkspace(new Factory(() => route), config);
        w.Connect();
        var s = await Ready(w);
        Check(s.Evidence.Contains(GroupAddress) && s.Evidence.Contains("127.0.0.1") && route.Joined);
        RecordBoth(w);
        byte[] raw = [6, 16, 5, 48, 0, 17, .. Ind];
        await Inject(port, raw);
        await Until(() => w.Bus.Count == 1);
        Check(w.Bus.Visible()[0].Capture.Input.Bytes.SequenceEqual(raw));
        await Inject(port, raw[..^1]);
        await Until(() => w.Protocol.Errors == 1);
        Check(w.Protocol.Snapshot()[^1].Raw.SequenceEqual(raw[..^1]));
        await Inject(port, [6, 16, 5, 48, 0, 16, .. Ind[..^1]]);
        await Until(() => w.Bus.Count == 2);
        Check(w.Bus.Visible()[1].Frame.Repeated.Limited && w.Group.Count == 1);
        using (var observer = Listener(port))
        {
            Check(await w.SendAsync(new(s, Service.组读, "1/2/3")) is { Submitted: true, ProtocolAck: null });
            await Expect(observer, Hex("0610053000112900BCE0110A0A03010000"));
        }
        await Until(() => w.Group.Count == 2);
        await Task.Delay(2150);
        Check(w.Current == s && w.Tx == 1 && w.Rx == 2 && w.Bus.Count == 3 && w.Recoveries == 0);
        Check(w.Bus.Visible()[2].Frame.Kind == FrameKind.Request && w.Group.Visible()[1].Frame.Service == Service.组读);
        await w.DisposeAsync();
        Check(!route.Joined && !w.ReleaseFailed);
        using var rebound = new UdpClient(new IPEndPoint(IPAddress.Any, port));
    }

    private sealed class Interrupted(ILinkAdapter adapter) : ILinkAdapter
    {
        public readonly CancellationTokenSource Interrupt = new();
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) => adapter.OpenAsync(log, token);
        public async Task RunAsync(LinkStream stream, CancellationToken token)
        {
            using var pair = CancellationTokenSource.CreateLinkedTokenSource(token, Interrupt.Token);
            try { await adapter.RunAsync(stream, pair.Token); }
            catch (OperationCanceledException) when (Interrupt.IsCancellationRequested)
            { throw new IOException("模拟本机网卡失效"); }
        }
        public Task<SendResult> SendAsync(AuthorizedFrame frame, CancellationToken token) => adapter.SendAsync(frame, token);
        public ValueTask DisposeAsync() { Interrupt.Dispose(); return adapter.DisposeAsync(); }
    }

    private static async Task RouteRecovery()
    {
        var config = new LinkOptions(Transport.Routing, Loop.Choice.Id, GroupAddress, FreePort());
        foreach (var invalid in new[] { config with { LocalId = "网卡不存在" }, config with { Remote = "127.0.0.1" } })
        {
            await using var rejected = new OnlineWorkspace(new Factory(() => new RoutingAdapter(invalid, Resolve)), invalid);
            rejected.Connect();
            await Until(() => rejected.Status.State == ConnectionState.故障);
            Check(rejected.Current == null && rejected.Tx == 0 && rejected.Status.Detail.Length != 0);
        }
        var initial = new RoutingAdapter(config, Resolve);
        var wrapped = new Interrupted(initial);
        int n = 0;
        await using var w = new OnlineWorkspace(new Factory(() => ++n == 1 ? wrapped : new RoutingAdapter(config, Resolve)),
            config, retryDelay: TimeSpan.FromMilliseconds(10));
        w.Connect();
        var old = await Ready(w);
        RecordBoth(w);
        Check(!(await w.SendAsync(new(old, Service.组读, "1/2/3"))).Submitted && w.Tx == 0);
        wrapped.Interrupt.Cancel();
        await Until(() => w.Current != null && w.Current != old);
        Check(n == 2 && !initial.Joined && w.LastFault.Contains("网卡失效"));
        await Inject(config.Port, [6, 16, 5, 48, 0, 17, .. Ind]);
        await Until(() => w.Group.Count == 1);
        Check(w.Group.Visible()[0].Capture.Session == w.Current && w.Recoveries == 1);
    }
}
