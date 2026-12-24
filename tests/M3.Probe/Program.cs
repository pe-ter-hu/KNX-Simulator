using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Ip;
using Knx.Routing;
using Knx.Tunneling;
using Knx.Usb;
using Knx.Usb.Windows;

// 独立现场复核入口。CI 仅构建，不枚举设备、不连接，不自动发送。
if (!OperatingSystem.IsWindows() || Console.IsInputRedirected)
{
    Console.WriteLine("仅在 Windows 交互终端运行。未打开接口。");
    return 2;
}
try
{
    var provider = new ProbeLinks();
    var kind = Ask("选择隔离测试线接口。1 隧道，2 路由，3 USB，其他退出") switch
    {
        "1" => Transport.Tunneling, "2" => Transport.Routing, "3" => Transport.Usb,
        _ => throw new OperationCanceledException()
    };
    var ports = provider.List(kind);
    for (int i = 0; i < ports.Count; ++i) Console.WriteLine($"{i + 1}  {ports[i].Label}");
    if (ports.Count == 0) throw new IOException("无可用接口。");
    if (!int.TryParse(Ask("输入接口序号"), out var index) || index <= 0 || index > ports.Count) return 2;
    var port = ports[index - 1];
    string remote = kind switch
    {
        Transport.Usb => "",
        Transport.Tunneling => Ask("网关 IPv4"),
        _ => Ask("组播 IPv4，例如 224.0.23.12")
    };
    int udp = kind == Transport.Usb ? 3671 : int.Parse(Ask("UDP 端口，例如 3671"));
    ushort source = 0;
    if (kind == Transport.Routing)
    {
        string address = Ask("路由源物理地址，须已分配且唯一，留空仅接收");
        if (address != "")
        {
            if (address.Split('.') is not [var a, var b, var c] || !byte.TryParse(a, out byte x) || x > 15 ||
                !byte.TryParse(b, out byte y) || y > 15 || !byte.TryParse(c, out byte z) || z == 0)
                throw new ArgumentException("源地址无效。");
            source = (ushort)(x << 12 | y << 8 | z);
        }
    }
    if (Ask($"即将连接 {port.Label} {kind} {remote}，输入 CONNECT 继续") != "CONNECT") return 0;
    await using var w = new OnlineWorkspace(provider, new(kind, port.Id, remote, udp, source));
    w.Connect();
    while (w.Current == null && w.Status.State != ConnectionState.故障) await Task.Delay(100);
    if (w.Current == null) throw new IOException(w.Status.Detail);
    w.Record(MonitorKind.Bus, true);
    w.Record(MonitorKind.Group, true);
    while (true)
    {
        Console.WriteLine($"{w.Status.State}  {w.Status.Detail}  会话 {w.Current?.SessionId}  最近故障 {w.LastFault}");
        Console.WriteLine($"RX {w.Rx}  TX {w.Tx}  解析 {w.Parsed}  异常 {w.ParseErrors}  丢弃 {w.Dropped}  恢复 {w.Recoveries}");
        foreach (var row in w.Bus.Visible().TakeLast(10))
            Console.WriteLine($"{row.Capture.Session.SessionId}/{row.Capture.Sequence} {row.Capture.CapturedAt:O} " +
                $"{row.Capture.Input.Direction} {row.FrameType} {row.Source} → {row.Target} {row.Confirmation} {row.Frame.RawHex}");
        string action = Ask("回车刷新，P 查看协议，R 单次组读，W 单次开关写，Q 断开");
        if (action == "Q") break;
        if (action == "P")
        {
            foreach (var previous in w.CompletedSessions)
                Console.WriteLine($"已结束 {previous.Session.SessionId} {previous.EndReason} " +
                    $"RX {previous.Rx} TX {previous.Tx} 解析 {previous.Parsed} 异常 {previous.ParseErrors} 丢弃 {previous.Dropped} " +
                    $"协议事件 {previous.ProtocolEvents} 协议异常 {previous.ProtocolErrors} {previous.LastProtocolError} {previous.Release?.Detail}");
            foreach (var e in w.Protocol.Snapshot().TakeLast(10))
                Console.WriteLine($"{e.At.Time:O} {e.Direction} {e.Description} {Frame.Hex(e.Raw)}");
        }
        if (action is not ("R" or "W") || w.Current is not { } current) continue;
        string target = Ask("目标测试组地址");
        string value = action == "W" ? Ask("DPT 1.001，输入 0 或 1") : "";
        if (action == "W" && value is not ("0" or "1")) continue;
        GroupCommand request = action == "R" ? new(current, Service.组读, target)
            : new(current, Service.组写, target, "1.001", value == "1" ? 1 : 0, 1);
        var issue = SendPolicy.Validate(w.Current, request, out var bytes);
        if (issue != "") { Console.WriteLine(issue); continue; }
        Console.WriteLine($"{current.InterfaceId} {current.Evidence} {request.Service} {target} {request.Dpt} {value}");
        Console.WriteLine($"适配前 cEMI  {Frame.Hex(bytes)}");
        if (Ask("将向真实总线提交一次请求。输入 SEND 确认，其他取消") == "SEND")
            Console.WriteLine((await w.SendAsync(request)).Message);
    }
    await w.DisposeAsync();
    Console.WriteLine(w.Status.Detail);
    return w.ReleaseFailed ? 1 : 0;
}
catch (OperationCanceledException) { return 0; }
catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }

static string Ask(string prompt)
{
    Console.WriteLine(prompt);
    return Console.ReadLine()?.Trim() ?? throw new OperationCanceledException();
}

internal sealed class ProbeLinks : ILinkProvider
{
    public IReadOnlyList<PortChoice> List(Transport kind) => kind == Transport.Usb
        ? WindowsHid.List() : LocalAddress.Enumerate().Select(n => n.Choice).ToArray();

    public ILinkAdapter Create(LinkOptions options) => options.Kind switch
    {
        Transport.Tunneling => new TunnelingAdapter(options),
        Transport.Routing => new RoutingAdapter(options),
        Transport.Usb => new UsbAdapter(WindowsHid.Open(options.LocalId)),
        _ => throw new NotSupportedException()
    };
}
