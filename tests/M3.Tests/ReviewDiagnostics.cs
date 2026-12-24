using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Routing;
using Knx.Usb;

namespace M3.Tests;

internal static partial class Program
{
    private static async Task SilentGateway()
    {
        using var control = Local();
        await using var w = StartTunnel(control);
        var client = await Accept(control, control);
        var session = await Ready(w);
        var first = w.DisposeAsync().AsTask();
        var second = w.DisposeAsync().AsTask();
        Check((await Next(control)).Buffer[3] == 9);
        await Task.WhenAll(first, second).WaitAsync(Deadline);
        Check(!w.ReleaseFailed && control.Available == 0 && w.Status.Detail.Contains("超时"));
        Check(w.CompletedSessions is [{ Release: { Outcome: ReleaseOutcome.超时, Status: null } } summary]
            && summary.Session == session && summary.ProtocolErrors == 1 && summary.Rx == 0 && summary.Tx == 0);
        using var rebound = new UdpClient(client);
    }

    private static async Task SessionArchive()
    {
        var links = Enumerable.Range(0, 11).Select(_ => new ManualLink()).ToArray();
        int index = 0;
        await using var w = new OnlineWorkspace(new Factory(() => links[index++]), UsbOptions, 2, TimeSpan.Zero);
        w.Connect();
        var s = await Ready(w);
        RecordBoth(w);
        for (int i = 0; i < 10; i++)
        {
            var link = links[i];
            var old = s;
            Check(w.Tx == 0 && w.Rx == 0 && w.Dropped == 0 && w.Protocol.Count == 0);
            w.Change(w.Bus, () =>
            {
                link.Emit();
                link.Stream.Deliver(Direction.TX, RawFormat.cEMI, Read, 0, Read.Length);
                link.Emit(); // 仅最后一条因容量丢弃
            });
            link.Stream.Protocol.Note(Arrival.Now(), Direction.Unknown, $"异常 {i}", [], true);
            link.Interrupted.SetException(new IOException($"中断 {i}"));
            await Until(() => w.Current != null && w.Current != old);
            s = await Ready(w);
            var history = w.CompletedSessions;
            Check(history.Length == Math.Min(8, i + 1) && history[0].Session == links[Math.Max(0, i - 7)].Stream.Session);
            Check(history[^1] is { Rx: 2, Tx: 1, Parsed: 2, Dropped: 1, ParseErrors: 0,
                ProtocolEvents: 1, ProtocolErrors: 1 } previous
                && previous.Session == old && previous.EndReason == $"中断 {i}" && previous.LastProtocolError == $"异常 {i}");
        }
        Check(w.Recoveries == 10 && w.Bus.Count == 20 && w.Group.Count == 20 && w.Parsed == 0 && w.Rx == 0);
        await w.DisposeAsync();
        Check(w.CompletedSessions[^1].Session == s && w.CompletedSessions[^1].Rx == 0);
    }

    private static async Task RouteDiagnostics()
    {
        int port = FreePort();
        var options = new LinkOptions(Transport.Routing, Loop.Choice.Id, GroupAddress, port);
        await using var w = new OnlineWorkspace(new Factory(() => new RoutingAdapter(options, Resolve)), options);
        w.Connect();
        var s = await Ready(w);
        RecordBoth(w);
        using var peer = Listener(port);
        peer.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Loopback.GetAddressBytes());
        peer.MulticastLoopback = true;
        byte[] lost = Hex("06100531000A04010102");
        byte[] busy = Hex("06100532000C0600012C0000");
        long start = w.Protocol.Count;
        foreach (var raw in new[] { lost, busy, Hex("06100531000A03010001"), Hex("06100532000B0600012C00") })
            await peer.SendAsync(raw, Multicast(port));
        await Until(() => w.Protocol.Count == start + 4);
        var events = w.Protocol.Snapshot().TakeLast(4).ToArray();
        Check(events[0].Error && events[0].Description.Contains("258 条") && events[0].Raw.SequenceEqual(lost));
        Check(!events[1].Error && events[1].Description.Contains("300 ms") && events[1].Raw.SequenceEqual(busy));
        Check(events[2].Error && events[3].Error && w.Protocol.Errors == 3);
        Check(w.Rx == 0 && w.Tx == 0 && w.Dropped == 0 && w.Bus.Count == 0 && w.Group.Count == 0);
        // 桌面采用的只收模式也必须接受同 IP、同端口的其他发送者。
        await peer.SendAsync(Hex("0610053000112900BCE011010A03010081"), Multicast(port));
        await Until(() => w.Group.Count == 1);
        Check(w.Rx == 1 && w.Bus.Count == 1 && !(await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
    }

    private static async Task ConcurrentTraffic()
    {
        const int pairs = 256;
        var device = new Hid();
        await using var w = new OnlineWorkspace(new Factory(() => new UsbAdapter(device)), UsbOptions);
        w.Connect();
        var s = await Ready(w);
        RecordBoth(w);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rx = Task.Run(async () =>
        {
            await start.Task;
            for (int i = 0; i < pairs; i++)
            {
                device.Receive(HidInd);
                if (i % 16 == 15) await Until(() => w.Tx >= i + 1);
            }
        });
        var tx = Task.Run(async () =>
        {
            await start.Task;
            for (int i = 0; i < pairs; i++)
            {
                Check((await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
                if (i % 16 == 15) await Until(() => w.Rx >= i + 1);
            }
        });
        start.SetResult();
        await Task.WhenAll(rx, tx).WaitAsync(Deadline);
        await Until(() => w.Group.Count == 2 * pairs);
        var group = w.Group.Visible();
        var bus = w.Bus.Visible();
        Check(device.Writes.Count == pairs + 4 && w.Rx == pairs && w.Tx == pairs && w.Parsed == 2 * pairs &&
            w.ParseErrors == 0 && w.Dropped == 0 && bus.Count == group.Count && w.Recoveries == 0);
        Check(bus.Count(r => r.Capture.Input.Direction == Direction.RX) == pairs);
        Check(bus.Count(r => r.Capture.Input.Direction == Direction.TX) == pairs);
        for (int i = 0; i < bus.Count; i++)
        {
            var c = bus[i].Capture;
            Check(ReferenceEquals(c, group[i].Capture) && c.Session == s && c.Sequence == (ulong)i + 1);
            Check(c.Frequency == Stopwatch.Frequency && c.T0 <= bus[i].Frame.T1 && c.ClockId == bus[0].Capture.ClockId);
            if (i == 0) Check(bus[i].PreviousGap == null);
            else Check(bus[i - 1].Capture.T0 <= c.T0 && bus[i - 1].Frame.T1 <= bus[i].Frame.T1 &&
                bus[i].PreviousGap >= TimeSpan.Zero && bus[i].PreviousGap == group[i].PreviousGap);
        }
    }
}
