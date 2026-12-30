using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Ip;
using Knx.ViewModels;

namespace M3.Tests;

internal static partial class Program
{
    private static readonly byte[] Ind = Hex("2900BCE011010A03010081");
    private static readonly byte[] Read = Hex("1100BCE000000A03010000");
    private static readonly byte[] Write = Hex("1100BCE000000A03010081");
    private static readonly byte[] Con = Hex("2E00BCE0110A0A03010081");
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    // Linux 隔离环境可能禁用全机网卡枚举。只对回环测试注入内核 IGMP 表中 lo 的实际接口号。
    private static LocalAddress Loop
    {
        get
        {
            if (!OperatingSystem.IsLinux())
                return LocalAddress.Enumerate().First(n => n.Address.Equals(IPAddress.Loopback));
            var row = File.ReadLines("/proc/net/igmp").Select(x => x.Split((char[]?)null,
                StringSplitOptions.RemoveEmptyEntries)).First(x => x.Length >= 2 && x[1] == "lo");
            return new(new("lo", "回环 127.0.0.1"), IPAddress.Loopback, int.Parse(row[0]));
        }
    }
    private static LocalAddress Resolve(string id) => OperatingSystem.IsLinux()
        ? id == Loop.Choice.Id ? Loop : throw new IOException("不存在的网卡")
        : LocalAddress.Resolve(id);
    private static byte[] Hex(string value) => Convert.FromHexString(value);
    private static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string reason = "")
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static async Task Until(Func<bool> test, [CallerArgumentExpression(nameof(test))] string reason = "")
    {
        using var limit = new CancellationTokenSource(Deadline);
        while (!test())
        {
            if (limit.IsCancellationRequested) throw new TimeoutException(reason);
            await Task.Delay(5);
        }
    }

    private static async Task<Session> Ready(OnlineWorkspace workspace)
    {
        await Until(() => workspace.Current != null || workspace.Status.State == ConnectionState.故障);
        return workspace.Current ?? throw new Exception(workspace.Status.Detail);
    }

    private sealed class Factory(Func<ILinkAdapter> create) : ILinkProvider
    {
        public int Opens;
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("fake", "模拟端口")];
        public ILinkAdapter Create(LinkOptions options) { Interlocked.Increment(ref Opens); return create(); }
    }

    private static void RecordBoth(OnlineWorkspace w)
    {
        w.Record(MonitorKind.Bus, true);
        w.Record(MonitorKind.Group, true);
    }

    private static async Task<int> Main(string[] args)
    {
        if(args is ["--m12-f07"]) return await DirectoryTests()?0:1;
        if(args is ["--m12-boundary"]) { await ProtocolBoundaryCases(); return 0; }
        if(args is ["--m12-f05-f06"]) return await EvidenceOrderCases()?0:1;
        if(args is ["--m12-session"]) { await SessionCases(); return 0; }
        if(args is ["--m12-f03-f04"]) return AddressEvidenceCases() ? 0 : 1;
        (string, Func<Task>)[] tests =
        [
            ("cEMI 地址、偏移、服务、方向、异常头与截短", Frames),
            ("发送契约、拒绝旧快照、离线、历史、独占、广播与非法写入", Policy),
            ("Tunneling 握手、双端点、应答、收发、重复及序号回绕", Tunnel),
            ("Tunneling 拒连、错误通道与超时不重发", TunnelReject),
            ("Tunneling 静默心跳、心跳失效、恢复与主动断开", Heartbeats),
            ("Tunneling 网关断开响应与恢复", PeerDisconnect),
            ("真实回环端口观察隧道切至离线 L、R 后无应答或重连", OfflineOnWire),
            ("Routing 指定网卡入组、收发、坏包、静默和退组", Route),
            ("Routing 入组拒绝、只收模式与失效恢复", RouteRecovery),
            ("USB 只读协商、收发、链路确认与原始报告", UsbTraffic),
            ("USB 非 cEMI、只听模式、缺少能力或连接的拒绝", UsbRestrictions),
            ("USB 拔插、总线中断、重连与取消", UsbRecovery),
            ("在线双页独立记录、暂停、恢复、清除、切回离线", Desktop),
            ("停止重连、清理失败与迟到回调隔离", Lifecycle),
            ("队列溢出、序号缺口与后续分发", QueueLoss),
            ("F01 校验断开响应的端点、服务、长度与通道", DisconnectValidation),
            ("F01 非零状态与本地释放分离", () => DisconnectFailure(true)),
            ("F01 无有效应答时有界等待并释放", () => DisconnectFailure(false)),
            ("F02 恢复中仅停止群组记录", () => StopDuringRecovery(MonitorKind.Group)),
            ("F02 恢复中仅停止总线记录", () => StopDuringRecovery(MonitorKind.Bus)),
            ("F03 同机同端口与临时端口分别接收，自发单计", LocalMulticastSenders),
            ("F01 静默网关与并发关闭只发一次断开请求", SilentGateway),
            ("S01 重连前排空并保存最近八个会话摘要", SessionArchive),
            ("S02 Routing Busy、Lost、异常长度及同端口只收", RouteDiagnostics),
            ("S03 并行收发 256 对的时序、计数和双页一致性", ConcurrentTraffic)
        ];
        int passed = 0;
        foreach (var (name, test) in tests)
        {
            try { await test().WaitAsync(TimeSpan.FromSeconds(30)); passed++; Console.WriteLine($"通过  {name}"); }
            catch (Exception error) { Console.Error.WriteLine($"失败  {name}\n{error}"); }
        }
        Console.WriteLine($"M3 本机回环及模拟测试 {passed}/{tests.Length}。未连接 KNX 硬件。");
        ProtocolTests();
        Check(AddressEvidenceCases(),"M12-F03、F04 同例复核");
        await SessionCases();
        Check(await EvidenceOrderCases(),"M12-F05、F06 及占用反证");
        await ProtocolBoundaryCases();
        Check(await DirectoryTests(),"M12-F07 对象表跨步及被动观察");
        return passed == tests.Length ? 0 : 1;
    }

    private static Session Model => new("在线", Guid.NewGuid(), Origin.Online, Mode.Link, 1,
        Capabilities.ForSample(Mode.Link) with { GroupRead = Support.Yes, GroupWrite = Support.Yes });

    private static Task Frames()
    {
        Frame Decode(byte[] bytes, Direction direction = Direction.RX)
        {
            var raw = KnxIp.Packet(KnxIp.Route, bytes);
            var sample = new Sample("测试", 0, 0, direction, RawFormat.KnxNetIp, [.. raw], "", "", "");
            return FrameDecoder.Decode(new Capture(Model, 1, sample, DateTimeOffset.Now, 1, "时钟", 1000)
                { LinkOffset = 6, LinkLength = bytes.Length });
        }

        var valid = Decode(Ind);
        Check(valid is { Service: Service.组写, IsGroup: true, ControlOffset: 8, Repeated.Value: false,
            Priority.Value: Priority.低, HopCount.Value: 6, Source.Value: 0x1101, Destination.Value: 0x0A03,
            BusAck.State: Availability.接口未提供 });
        Check(Decode(Hex("2903040100BCE011010A03010040")) is { ControlOffset: 11, Service: Service.组响应 });
        Check(Decode(Hex("2903040200BCE011010A03010040")).Status == ParseStatus.局部);
        Check(Decode(Con) is { IsGroup: false, LinkConfirmation.Value: true });
        Check(Decode(Hex("2E00BDE011010A03010081")).LinkConfirmation.Value == false);
        Check(Decode(Hex("2900BCE011010000010081")) is { AddressKind: AddressKind.Broadcast, IsGroup: false });
        Check(Decode(Hex("2900BCE011010A0302008101")).Status == ParseStatus.局部);
        Check(Decode(Write).Status == ParseStatus.失败);
        Check(Decode(Read, Direction.TX).Service == Service.组读);
        for (int size = 0; size < Ind.Length; size++)
        {
            var bad = Decode(Ind[..size]);
            Check(!bad.IsGroup && bad.Status != ParseStatus.完整 && bad.Reason.Length != 0);
            Check(bad.Repeated.State == (size < 3 ? Availability.解析失败 : Availability.可信度受限));
        }
        var random = new Random(31);
        for (int i = 0; i < 1000; i++)
        {
            var input = new byte[random.Next(1, 265)];
            random.NextBytes(input);
            input[0] = 0x29;
            var f = Decode(input);
            Check(f.Capture.Input.Bytes.AsSpan()[6..].SequenceEqual(input));
        }
        return Task.CompletedTask;
    }

    private static Task Policy()
    {
        var s = Model;
        var command = new GroupCommand(s, Service.组写, "1/2/3", "1.001", 1, 1);
        Check(SendPolicy.Validate(s, command, out var encoded) == "" && encoded.SequenceEqual(Write));
        Check(SendPolicy.Validate(s, new(s, Service.组写, "1/2/3", "5.001", 50, 8), out var percent) == ""
            && percent.SequenceEqual(Hex("1100BCE000000A0302008080")));
        foreach (var wrong in new[] { s with { Origin = Origin.Offline }, s with { Origin = Origin.Replay },
            s with { Mode = Mode.BusMonitor }, s with { Capabilities = s.Capabilities with { GroupWrite = Support.Unknown } },
            s with { Capabilities = s.Capabilities with { ExclusiveRequired = Support.Unknown } } })
            Check(SendPolicy.Validate(wrong, command with { Expected = wrong }, out _) != "");
        foreach (var address in new[] { "0/0/0", "32/0/1", "1/8/0", "1/0/256", "01/1/1", "-1/1/1", "1/1", "" })
            Check(SendPolicy.Validate(s, command with { Target = address }, out _) != "");
        foreach (var wrong in new[] { command with { Dpt = "" }, command with { Bits = 8 }, command with { Value = 2 },
            command with { Value = 0.1m }, command with { Expected = s with { CapabilityRevision = 2 } },
            command with { Expected = s with { } }, command with { Service = Service.组读 },
            command with { Service = Service.组响应 }, command with { Value = 101, Dpt = "5.001", Bits = 8 } })
            Check(SendPolicy.Validate(s, wrong, out _) != "");
        return Task.CompletedTask;
    }
}
