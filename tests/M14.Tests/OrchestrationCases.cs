using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static void OrchestrationCases()
    {
        foreach (var fault in Enum.GetValues<Failure>())
        {
            Test($"{fault} · 处理、反馈与恢复", () =>
            {
                var d = Make() with { DelayMs = 20, TimeoutMs = 50, Fault = fault };
                using var s = Start(d);
                Write(s,d.Ports[0],1);
                s.Advance(19);
                Check(State(s,d,Channel.电源) == 0);
                s.Advance(1);
                if (fault == Failure.超时)
                {
                    Check(s.Pending == 1);
                    s.Advance(30);
                }
                var events = Events(s);
                var feedback = events.SingleOrDefault(e => e.Kind == EventKind.模拟反馈);
                switch (fault)
                {
                    case Failure.正常: Check(feedback?.Value?.Number == 1 && State(s,d,Channel.电源) == 1); break;
                    case Failure.错误反馈:
                        Check(feedback?.Quality == Quality.错误反馈 && feedback.Value?.Number == 0 && State(s,d,Channel.电源) == 1);
                        break;
                    case Failure.状态不一致:
                        Check(feedback?.Quality == Quality.不一致 && feedback.Value?.Number == 0 && State(s,d,Channel.电源) == 0);
                        break;
                    default:
                        Check(feedback == null && events.Last().Quality.ToString() == fault.ToString() && State(s,d,Channel.电源) == 0);
                        break;
                }
                s.SetFault(d.Id, Failure.正常);
                Write(s,d.Ports[0],1); s.Advance(20);
                Read(s,d.Ports[1]); s.Advance(20);
                Check(Events(s).Last() is { Kind: EventKind.读取响应, Quality: Quality.正常, Value.Number: 1 });
            });
        }
        Test("期限相等按超时处理，不能迟到生效", () =>
        {
            var d = Make() with { DelayMs = 100, TimeoutMs = 100 };
            using var s = Start(d);
            Write(s,d.Ports[0],1); s.Advance(5000);
            Check(Events(s).Last().Quality == Quality.超时 && State(s,d,Channel.电源) == 0 && s.Scheduled == 0);
        });
        Test("故障切换取消旧延时和过渡，恢复不重发", () =>
        {
            var d = Make(DeviceKind.调光) with { DelayMs = 10, FadeMs = 100 };
            using var s = Start(d);
            Write(s,d.Ports[2],100); s.Advance(60);
            Write(s,d.Ports[2],30);
            s.SetFault(d.Id, Failure.离线); s.SetFault(d.Id, Failure.正常);
            s.Advance(200);
            Check(State(s,d,Channel.亮度) == 50 && s.Cancelled == 2);
            Check(Events(s).All(x => x.Kind != EventKind.模拟反馈));
        });
        Test("暂停拒绝输入，停止清空调度和未交付事件，重新运行隔离", () =>
        {
            var d = Make(DeviceKind.温度) with { PeriodMs = 100, DelayMs = 20, Step = 1 };
            using var s = Start(d);
            s.Advance(100); s.Pause(); Reject(() => Write(s,d.Ports[0],10));
            s.Dispose(); s.Dispose(); Reject(() => s.Resume()); Reject(() => s.Advance(200));
            using var next = Start(d);
            Check(s.Mode == RunState.停止 && s.Scheduled == 0 && !s.TryRead(out _) && s.Lost == 1 &&
                s.Cancelled == 2 && s.Run != next.Run && State(next,d,Channel.温度) == 20);
        });
        Test("停用变化触发，仍允许手动读与周期上报", () =>
        {
            var d = Make(DeviceKind.温度) with { PeriodMs = 100, ReportChanges = false };
            using var s = Start(d);
            Write(s,d.Ports[0],25);
            Read(s,d.Ports[0]);
            Check(Events(s).Single(e => e.Kind is EventKind.读取响应 or EventKind.模拟反馈).Value?.Number == 25);
            s.Advance(100);
            Check(Events(s).Last() is { Kind: EventKind.模拟反馈, Value.Number: 25 });
        });
        Test("多设备组写、消息重入、读响应不联动", () =>
        {
            var a = Bind(Make(),0,"1/1/1");
            var b = Bind(Make(n:2),0,"1/1/1") with { DelayMs = 10 };
            var c = Bind(Make(DeviceKind.移动,3),0,"1/1/1");
            using var s = Start(a,b,c);
            var id = Guid.NewGuid();
            Check(s.WriteGroup("1/1/1","1.001",new(ValueKind.开关,1),id));
            Check(!s.WriteGroup("1/1/1","1.001",new(ValueKind.开关,0),id));
            Check(State(s,a,Channel.电源) == 1 && State(s,b,Channel.电源) == 0);
            s.Advance(10);
            Check(State(s,b,Channel.电源) == 1 && Events(s).All(x => x.Correlation == id));
            Read(s,c.Ports[0]);
            Check(Events(s).Length == 3 && State(s,a,Channel.电源) == 1);
            Reject(() => s.WriteGroup("1/1/1","1.018",new(ValueKind.开关,1)));
        });
        Test("传感器主动上报，跨设备延时回环只处理一次", () =>
        {
            var a = Bind(Bind(Make(),0,"1/1/1"),1,"1/1/2");
            var b = Bind(Bind(Make(n:2),0,"1/1/2"),1,"1/1/1") with { DelayMs = 100 };
            var c = Bind(Make(DeviceKind.移动,3),0,"1/1/1");
            using var s = Start(a,b,c);
            Write(s,c.Ports[0],1); s.Advance(10000);
            var rows = Events(s);
            Check(s.Loops == 1 && s.Scheduled == 0 && State(s,a,Channel.电源) == 1 && State(s,b,Channel.电源) == 1);
            Check(rows.Last().Kind == EventKind.回环拦截 && rows.All(e => e.Correlation == rows[0].Correlation));
            Check(rows.Skip(1).All(e => rows.Any(q => q.Id == e.Cause && q.Id.Sequence < e.Id.Sequence)));
        });
        Test("错误反馈不能驱动其他设备", () =>
        {
            var a = Bind(Make(),1,"1/2/3") with { Fault = Failure.错误反馈 };
            var b = Bind(Make(n:2),0,"1/2/3");
            using var s = Start(a,b);
            Write(s,a.Ports[0],0);
            Check(State(s,b,Channel.电源) == 0 && Events(s).All(e => e.DeviceId == a.Id));
        });
        Test("同 DPT 不同设备范围不越界", () =>
        {
            var a = Bind(Make(DeviceKind.温度),0,"1/2/3");
            var b = Bind(Make(DeviceKind.地暖,2),2,"1/2/3");
            using var s = Start(a,b);
            Write(s,a.Ports[0],-10);
            Check(State(s,b,Channel.设定温度) == 22 && Events(s).Last().Quality == Quality.已拦截);
        });
        Test("并发 32 台同一时刻到期，重复消息按身份拒绝", () =>
        {
            var devices = Enumerable.Range(1,32).Select(n => Make(n:n) with { DelayMs = 50 }).ToArray();
            using var s = Start(devices);
            Parallel.ForEach(devices, d =>
            {
                var p = d.Ports[0];
                var id = Guid.NewGuid();
                for (int i=0; i<8; i++) Check(s.Submit(p.Id,p.Dpt,Value(p,1),id) == (i == 0));
            });
            s.Advance(50);
            var rows = Events(s);
            Check(rows.Length == 128 && rows.Select(e => e.Id.Sequence).SequenceEqual(Enumerable.Range(1,128).Select(i => (long)i)));
            Check(devices.All(d => State(s,d,Channel.电源) == 1));
        });
        Test("同一脚本重复运行十次，推进分段不同结果相同", () =>
        {
            var d = Make(DeviceKind.色温) with { DelayMs = 10, FadeMs = 500 };
            string[] Replay(int delta)
            {
                using var s = Start(d);
                Write(s,d.Ports[2],80); s.Advance(60);
                Write(s,d.Ports[5],6000); Write(s,d.Ports[2],20);
                for (int i=0;i<1000;i+=delta) s.Advance(delta);
                return Events(s).Select(e => $"{e.Id.Sequence}/{e.Cause?.Sequence}/{e.Time:O}/{e.ObjectId}/{e.Kind}/{e.Value}/{e.Quality}").ToArray();
            }
            var reference = Replay(1000);
            for (int i=0;i<10;i++) Check(Replay(10).SequenceEqual(reference));
        });
        Test("消费者停读与事件溢出可见，后续命令拒绝", () =>
        {
            var d = Make();
            using var s = new Simulator(Set(d),capacity:4);
            Write(s,d.Ports[0],1);
            Reject(() => Write(s,d.Ports[0],0));
            Check(s.Mode == RunState.故障 && s.Error.Contains("队列") && s.Lost == 5 && s.Pending == 0);
            Reject(() => Read(s,d.Ports[1]));
        });
        Test("调度积压到限，故障停止清空 2048 个任务", () =>
        {
            var d = Make() with { DelayMs = 500 };
            using var s = Start(d);
            for (int i=0; i<2048; i++) Write(s,d.Ports[0],1);
            Reject(() => Write(s,d.Ports[0],1));
            Check(s.Mode == RunState.故障 && s.Scheduled == 0 && s.Cancelled == 2048);
        });
        Test("群组事件冻结、检索、去重、来源核验和重启隔离", () =>
        {
            var d = Bind(Make(),0,"1/2/3");
            using var s = Start(d);
            var page = new GroupEvents();
            page.Attach(s.EventStream,null);
            Write(s,d.Ports[0],1);
            var rows = Events(s);
            page.Append(rows);
            page.Append(rows);
            Check(page.Count == 4 && page.Rejected == 4 && page.Rows.First().Kind == EventKind.模拟反馈);
            page.Filter = "1/2/3";
            Check(page.Rows.Length == 2 && page.Rows[0].Details.Contains(d.Id.ToString("N")));
            page.Frozen = true;
            Write(s,d.Ports[0],0); page.Append(Events(s));
            Check(page.Count == 8 && page.Rows.Length == 2);
            page.Frozen = false; Check(page.Rows.Length == 4);
            page.Append([rows[0] with { Id = new(s.Run,9), Capture = new(Guid.NewGuid(),1) }]);
            page.Detach(s.Run);
            page.Attach(new EventPublisher().Stream,null); page.Append(rows);
            Check(page.Count == 8 && page.Rejected == 9);
            page.Clear.Execute(null);
            Check(page.Count == 0 && page.Rows.Length == 0);
        });
    }
}
