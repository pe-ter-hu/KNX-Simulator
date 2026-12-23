using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.ViewModels;

namespace M3.Tests;

// 仅使用首轮已有的公开接口，便于将相同用例放回原代码复核。
internal static partial class Program
{
    private static async Task DisconnectValidation()
    {
        using var control = Local();
        using var data = Local();
        await using var w = StartTunnel(control);
        var client = await Accept(control, data);
        var session = await Ready(w);
        var close = w.DisposeAsync().AsTask();
        var request = await Next(control);
        Check(request.RemoteEndPoint.Equals(client) && request.Buffer.Length == 16 &&
              request.Buffer.AsSpan(0, 8).SequenceEqual(Hex("0610020900101100")));
        Check(w.Current == null && !(await w.SendAsync(new(session, Service.组读, "1/2/3"))).Submitted);
        var response = Hex("0610020A00081100");
        await data.SendAsync(response, client); // 同 IP、错误端口
        await control.SendAsync(Hex("0610020A00081200"), client); // 错误通道
        await control.SendAsync(Hex("0610020A00071100"), client); // 声明长度不符
        await control.SendAsync(Hex("0610020800081100"), client); // 心跳
        await Task.Delay(60);
        Check(!close.IsCompleted && w.Status.State == ConnectionState.断开中, "有效 020A 到达之前已经结束");
        await control.SendAsync(response, client);
        await close.WaitAsync(Deadline);
        Check(w.Status.State == ConnectionState.未连接 && !w.ReleaseFailed);
        Check(w.Status.Detail.Contains("本地") && w.Status.Detail.Contains("网关已确认"));
        Check(w.Protocol.Snapshot().Any(e => e.Direction == Direction.RX && !e.Error && e.Raw.SequenceEqual(response)));
        Check(w.Protocol.Errors >= 4 && w.Tx == 0 && w.Rx == 0 && control.Available == 0);
        using var rebound = new UdpClient(client);
    }

    private static async Task DisconnectFailure(bool reject)
    {
        using var control = Local();
        await using var w = StartTunnel(control);
        var client = await Accept(control, control);
        await Ready(w);
        var clock = Stopwatch.StartNew();
        var close = w.DisposeAsync().AsTask();
        Check((await Next(control)).Buffer[3] == 9);
        if (reject) await control.SendAsync(Hex("0610020A00081121"), client);
        else
        {
            // 持续错误响应不能重置总期限。
            while (!close.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(2))
            {
                await control.SendAsync(Hex("0610020A00081200"), client);
                await Task.WhenAny(close, Task.Delay(40));
            }
        }
        await close.WaitAsync(Deadline);
        Check(!w.ReleaseFailed && w.Current == null && w.Status.State == ConnectionState.未连接);
        Check(w.Status.Detail.Contains("本地") && !w.Status.Detail.Contains("网关已确认")
            && w.Status.Detail.Contains(reject ? "0x21" : "超时"), w.Status.Detail);
        Check(w.Protocol.Errors > 0 && control.Available == 0);
        if (!reject) Check(clock.Elapsed >= TimeSpan.FromMilliseconds(500) && clock.Elapsed < TimeSpan.FromSeconds(2));
        using var rebound = new UdpClient(client);
    }

    private static async Task StopDuringRecovery(MonitorKind stopped)
    {
        var first = new ManualLink();
        var second = new ManualLink();
        int opens = 0;
        await using var w = new OnlineWorkspace(new Factory(() => ++opens == 1 ? first : second),
            UsbOptions, retryDelay: TimeSpan.FromMilliseconds(500));
        w.Connect();
        var old = await Ready(w);
        var other = stopped == MonitorKind.Group ? MonitorKind.Bus : MonitorKind.Group;
        var page = new MonitorViewModel(w, stopped);
        var keep = new MonitorViewModel(w, other);
        page.Record.Execute(null);
        keep.Record.Execute(null);
        first.Emit();
        await Until(() => page.Count == 1 && keep.Count == 1);
        first.Interrupted.SetResult();
        await Until(() => w.Status.State == ConnectionState.恢复中);
        page.Update();
        keep.Update();
        bool allowed = page.Record.CanExecute(null);
        string before = page.State;
        page.Record.Execute(null);
        bool stoppedNow = !page.Recording && !page.Record.CanExecute(null) && page.State.Contains("已停止");
        bool otherUnchanged = keep.Recording && keep.Record.CanExecute(null) && !keep.State.Contains("已停止");
        await Until(() => w.Current != null && w.Current != old);
        second.Emit();
        await Until(() => keep.Count == 2);
        w.Change(w.Bus, () => { }); // 排空同一捕获在两个监视器中的分发
        page.Update();
        keep.Update();
        Check(allowed && before.Contains("恢复") && !before.Contains("已停止") && stoppedNow &&
            otherUnchanged && !page.Recording && page.Count == 1 && keep.Count == 2,
            $"{stopped} 恢复期状态={before}，可停止={allowed}，恢复后本页/另一页={page.Count}/{keep.Count}");
        Check(page.Record.CanExecute(null) && page.RecordLabel == "开始记录");
        page.Record.Execute(null);
        second.Emit();
        await Until(() => page.Count == 2 && keep.Count == 3);
        Check(page.Rows.Count == 1);
        page.Update();
        Check(page.Rows[1].Sequence == 2 && page.Rows[1].Record.Capture.Session == w.Current);
    }

    private static async Task LocalMulticastSenders()
    {
        int port = FreePort();
        var config = new LinkOptions(Transport.Routing, Loop.Choice.Id, GroupAddress, port, 0x110A);
        await using var w = new OnlineWorkspace(new Factory(() => new Knx.Routing.RoutingAdapter(config, Resolve)), config);
        w.Connect();
        var s = await Ready(w);
        RecordBoth(w);
        using var peer = Listener(port);
        peer.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Loopback.GetAddressBytes());
        peer.MulticastLoopback = true;
        byte[] raw = Hex("0610053000112900BCE0110A0A03010000");
        await peer.SendAsync(raw, Multicast(port));
        var same = await Next(peer);
        Check(same.RemoteEndPoint.Equals(new IPEndPoint(IPAddress.Loopback, port)));
        await Inject(port, raw);
        var temporary = await Next(peer);
        Check(temporary.RemoteEndPoint.Address.Equals(IPAddress.Loopback) && temporary.RemoteEndPoint.Port != port);
        // 用后续协议帧标记此前数据报已取走，无需靠睡眠判断丢包。
        await Inject(port, Hex("06100531000A04000002"));
        await Until(() => w.Protocol.Errors > 0);
        w.Change(w.Bus, () => { });
        Check(w.Rx == 2 && w.Group.Count == 2 && w.Bus.Count == 2, $"同 IP 两个发送者实收 {w.Rx}/2");
        await Next(peer);
        Check((await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
        var sent = await Next(peer);
        Check(sent.Buffer.SequenceEqual(raw) && sent.RemoteEndPoint.Port != port);
        await peer.SendAsync(raw, Multicast(port)); // 本机发送前后完全相同的内容均不能去重。
        await Until(() => w.Group.Count >= 4);
        w.Change(w.Bus, () => { });
        Check(w.Rx == 3 && w.Tx == 1 && w.Bus.Count == 4 && w.Group.Count == 4 && w.Dropped == 0);
        Check(w.Bus.Visible().All(row => row.Capture.Input.Bytes.SequenceEqual(raw)));
        await w.DisposeAsync();
        using var rebound = new UdpClient(sent.RemoteEndPoint);
    }
}
