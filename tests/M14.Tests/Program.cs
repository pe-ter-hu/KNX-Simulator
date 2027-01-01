using System.Runtime.CompilerServices;
using Knx.Events;
using Knx.Simulation;

internal static partial class Program
{
    private static int _passed;
    private static void Check(bool value, [CallerArgumentExpression(nameof(value))] string reason = "")
    {
        if (!value) throw new InvalidOperationException(reason);
    }

    private static void Test(string name, Action verify)
    {
        try { verify(); }
        catch (Exception ex) { throw new InvalidOperationException(name, ex); }
        Console.WriteLine($"M14|{++_passed:D3}|{name}|通过");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or
            System.Text.Json.JsonException or ArgumentException or IOException) { return; }
        throw new Exception("意外接受非法操作");
    }

    private static Device Make(DeviceKind kind = DeviceKind.开关, int n = 1) =>
        Profiles.Create(kind, $"测试{n}", $"1.1.{n}");
    private static Configuration Set(params Device[] devices) => new(1, null, [.. devices]);
    private static Device Bind(Device d, int i, string group, Guid? reference = null) =>
        d with { Ports = d.Ports.SetItem(i, d.Ports[i] with { Group = group, ProjectGroup = reference }) };
    private static Simulator Start(params Device[] devices) => new(Set(devices), start: DateTimeOffset.UnixEpoch);
    private static PointValue Value(Port p, decimal n) => Profiles.Spec(p.Channel).Check(n);
    private static void Write(Simulator run, Port p, decimal n) => Check(run.Submit(p.Id, p.Dpt, Value(p, n)));
    private static void Read(Simulator run, Port p) => Check(run.Submit(p.Id, p.Dpt, null));
    private static decimal State(Simulator run, Device d, Channel c) => run.State(d.Output(c).Id).Number;
    private static BusinessEvent[] Events(IBusinessEvents run)
    {
        var list = new List<BusinessEvent>();
        while (run.TryRead(out var item)) list.Add(item!);
        return [.. list];
    }

    private static async Task Main(string[] args)
    {
        if (args is ["--crash", var path]) { SimulateExit(path); return; }
        if (args is ["--m14-compare"]) { await ReviewInputs(true); return; }
        if (args is ["--m14-f06-compare"]) { await LightReview(true); return; }
        ConfigurationCases();
        BehaviorCases();
        OrchestrationCases();
        await IsolationCases();
        await ReviewInputs(false);
        await StorageReview();
        TimingReview();
        TraceReview();
        await PendingReview();
        await CompatibilityReview();
        Console.WriteLine($"第二轮定向修订新增 {_passed - 96} 组，第一轮保留 96 组。");
        int previous = _passed;
        Check(previous == 184);
        await LightReview(false);
        Console.WriteLine($"第三轮 M14-F06 新增 {_passed - previous} 组。");
        Console.WriteLine($"M14 纯模拟专项 {_passed}/{_passed}。无真实设备。");
    }

    private static void BehaviorCases()
    {
        foreach (var kind in Enum.GetValues<DeviceKind>())
        {
            Test($"{kind} · 全对象初值、上下界、读写与因果", () =>
            {
                var d = Make(kind);
                using var s = Start(d);
                foreach (var p in d.Ports)
                {
                    var spec = Profiles.Spec(p.Channel);
                    if (!p.Writable)
                    {
                        Read(s, p);
                        var rows = Events(s);
                        Check(rows.Length == 3 && rows[0].Value == null && rows[2].Kind == EventKind.读取响应);
                        Check(rows[2].Value == s.State(p.Id) && rows[2].Cause == rows[1].Id);
                    }
                    else Reject(() => Read(s, p));
                    foreach (var v in new[] { spec.Min, spec.Max })
                    {
                        Write(s, p, v);
                        var rows = Events(s);
                        Check(rows[0].Kind == (p.Writable ? EventKind.控制请求 : EventKind.主动输入));
                        Check(rows[1].Kind == EventKind.处理结果 && rows[1].Cause == rows[0].Id);
                        Check(rows.All(x => x.Correlation == rows[0].Correlation && x.Source == EventSource.虚拟设备 &&
                            x.Capture == null && x.Id.Run == s.Run && x.Time == DateTimeOffset.UnixEpoch));
                        if (p.Channel != Channel.相对调光) Check(State(s, d, p.Channel) == v);
                        Check(rows.Any(x => x.Kind == EventKind.当前状态));
                    }
                }
            });
            Test($"{kind} · 非法 DPT、类型、范围与停用", () =>
            {
                var d = Make(kind);
                using var s = Start(d);
                using var off = Start(d with { Enabled = false });
                foreach (var p in d.Ports)
                {
                    var spec = Profiles.Spec(p.Channel);
                    Reject(() => s.Submit(p.Id, "1.999", Value(p, spec.Min)));
                    Reject(() => s.Submit(p.Id, p.Dpt, new((ValueKind)99, 0)));
                    Reject(() => s.Submit(p.Id, p.Dpt, new(spec.Kind, spec.Min - 1)));
                    Reject(() => s.Submit(p.Id, p.Dpt, new(spec.Kind, spec.Max + 1)));
                    Reject(() => Write(off, p, p.Initial));
                }
                Check(s.Pending == 0 && off.Scheduled == 0);
            });
        }

        Test("初值保持、重复输入与消息身份去重", () =>
        {
            var d = Make();
            d = d with { Ports = d.Ports.SetItem(1, d.Ports[1] with { Initial = 1 }) };
            using var s = Start(d);
            var p = d.Ports[0];
            var id = Guid.NewGuid();
            Check(State(s, d, Channel.电源) == 1 && s.Submit(p.Id, p.Dpt, Value(p, 1), id));
            Check(!s.Submit(p.Id, p.Dpt, Value(p, 0), id));
            Check(Events(s).Single(e => e.Kind == EventKind.处理结果).Quality == Quality.重复);
            s.Advance(60000);
            Check(State(s, d, Channel.电源) == 1);
            Write(s, p, 0);
            Check(State(s, d, Channel.电源) == 0);
        });
        Test("调光步码、限幅、停止后旧终点失效", () =>
        {
            var d = Make(DeviceKind.调光) with { FadeMs = 1000 };
            using var s = Start(d);
            Write(s, d.Ports[4], 2);
            s.Advance(500);
            Check(State(s, d, Channel.亮度) == 25 && State(s, d, Channel.电源) == 1);
            Write(s, d.Ports[4], 0);
            s.Advance(1000);
            Check(State(s, d, Channel.亮度) == 25 && s.Cancelled == 1 && s.Scheduled == 0);
            foreach (var step in new[] { 1, -1 })
            {
                Write(s, d.Ports[4], step);
                s.Advance(1000);
                Check(State(s, d, Channel.亮度) == (step == 1 ? 100 : 0));
            }
        });
        Test("亮度记忆、关闭再开启、色温不重置", () =>
        {
            var d = Make(DeviceKind.色温);
            using var s = Start(d);
            Write(s, d.Ports[2], 37);
            Write(s, d.Ports[5], 5000);
            Write(s, d.Ports[0], 0);
            Check(State(s,d,Channel.亮度) == 0);
            Write(s, d.Ports[0], 1);
            Check(State(s,d,Channel.亮度) == 37 && State(s,d,Channel.色温) == 5000);
        });
        foreach (int delay in new[] { 100, 1000, 2000, 4000 })
        foreach (bool reverse in new[] { false, true })
        {
            Test($"灯光独立过渡 2000 ms · 间隔 {delay} ms · 先{(reverse ? "色温" : "亮度")}", () =>
            {
                var d = Make(DeviceKind.RGB) with { FadeMs = 2000 };
                using var s = Start(d);
                Write(s, d.Ports[reverse ? 5 : 2], reverse ? 3000 : 80);
                s.Advance(delay);
                Write(s, d.Ports[reverse ? 2 : 5], reverse ? 80 : 3000);
                Write(s, d.Ports[7], 0xff0000);
                s.Advance(1000);
                Check(State(s,d,Channel.RGB) == 0xff8080);
                s.Advance(1000);
                Check(State(s,d,Channel.RGB) == 0xff0000 && State(s,d,Channel.色温) == 3000 &&
                    State(s,d,Channel.亮度) == 80 && s.Scheduled == 0);
                var rows = Events(s);
                Check(rows.Count(x => x.Kind == EventKind.模拟反馈) == 4 && s.Cancelled == 0);
            });
        }
        foreach (var (index, target, replacement) in new[] { (2,100,15), (5,6000,3300), (7,0xff0000,0x112233) })
        {
            Test($"重定向对象 {index}，原终点前后均无旧反馈", () =>
            {
                var d = Make(DeviceKind.RGB) with { FadeMs = 2000 };
                using var s = Start(d);
                var p = d.Ports[index];
                Write(s,p,target);
                s.Advance(700);
                var current = State(s,d,p.Channel);
                Write(s,p,replacement);
                Check(State(s,d,p.Channel) == current);
                s.Advance(1300);
                Check(!Events(s).Any(x => x.Kind == EventKind.模拟反馈));
                s.Advance(700);
                Check(State(s,d,p.Channel) == replacement && s.Cancelled == 1);
                Check(Events(s).Single(e => e.ChannelMatches(d.Output(p.Channel))).Value?.Number == replacement);
            });
        }
        Test("空调模式子集与非法风速、RGB 解析", () =>
        {
            var d = Make(DeviceKind.空调);
            using var s = Start(d);
            foreach (int v in new[] { 0,1,3,9,14 }) Write(s,d.Ports[2],v);
            Reject(() => s.Submit(d.Ports[2].Id, "20.105", new(ValueKind.枚举, 2)));
            Reject(() => s.Submit(d.Ports[^2].Id, "5.010", new(ValueKind.枚举, 1.5m)));
            Check(Profiles.Spec(Channel.RGB).Parse("#00AAff").Number == 0xaaff);
            Reject(() => Profiles.Spec(Channel.RGB).Parse("#FF"));
            Check(State(s,d,Channel.模式) == 14);
        });
        foreach (var kind in Enum.GetValues<DeviceKind>().Where(Profiles.IsSensor))
        {
            Test($"{kind} · 手动变化、周期、暂停与跨周期", () =>
            {
                var d = Make(kind) with { PeriodMs = 100, Step = 1 };
                using var s = Start(d);
                var p = d.Ports[0];
                Write(s,p,p.Initial);
                Check(Events(s).All(e => e.Kind != EventKind.模拟反馈));
                s.Advance(99);
                s.Pause(); s.Advance(1000);
                Check(s.ElapsedMs == 99 && s.Pending == 0);
                s.Resume(); s.Advance(101);
                var feedback = Events(s).Where(e => e.Kind == EventKind.模拟反馈).ToArray();
                Check(feedback.Length == 2 && feedback[0].ElapsedMs == 100 && feedback[1].ElapsedMs == 200);
                Check(feedback[0].Value?.Number == p.Initial + 1 && feedback[1].Value?.Number ==
                    (Profiles.Spec(p.Channel).Kind == ValueKind.开关 ? 0 : p.Initial + 2));
            });
        }
    }
    private static bool ChannelMatches(this BusinessEvent item, Port port) =>
        item.ObjectId == port.Id && item.Kind == EventKind.模拟反馈;
}
