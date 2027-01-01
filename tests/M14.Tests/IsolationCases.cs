using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Events;
using Knx.Offline;
using Knx.Simulation;
using Knx.ViewModels;
using LinkDirection = Knx.Core.Contracts.Direction;

internal static partial class Program
{
    private sealed class Probe : ILinkProvider, ILinkAdapter
    {
        public int Sends;
        public readonly TaskCompletionSource<LinkStream> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("memory", "内存接口")];
        public ILinkAdapter Create(LinkOptions options) => this;
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) =>
            Task.FromResult(new LinkProfile("内存接口", Capabilities.ForSample(Mode.Link) with
                { GroupRead = Support.Yes, GroupWrite = Support.Yes }, "仅测试替身"));
        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            Ready.SetResult(stream);
            return Task.Delay(Timeout.Infinite, token);
        }
        public Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
        {
            Interlocked.Increment(ref Sends);
            throw new InvalidOperationException("禁止从模拟触发发送。");
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task IsolationCases()
    {
        Test("事件和模拟程序集无驱动、网络、本机调用、管理或编程入口", () =>
        {
            foreach (var assembly in new[] { typeof(Simulator).Assembly, typeof(BusinessEvent).Assembly })
            {
                Check(assembly.GetReferencedAssemblies().All(n => n.Name == "Knx.Events" || n.Name!.StartsWith("System.")));
                using var file = File.OpenRead(assembly.Location);
                using var pe = new PEReader(file);
                var metadata = pe.GetMetadataReader();
                foreach (var type in metadata.TypeReferences)
                {
                    var ns = metadata.GetString(metadata.GetTypeReference(type).Namespace);
                    Check(!(ns == "System.Net" || ns.StartsWith("System.Net.") || ns == "System.IO.Ports"));
                }
                foreach (var method in metadata.MethodDefinitions)
                    Check((metadata.GetMethodDefinition(method).Attributes & MethodAttributes.PinvokeImpl) == 0);
            }
            foreach (var assembly in new[] { typeof(Capture).Assembly, typeof(OnlineWorkspace).Assembly,
                typeof(MonitorBuffer).Assembly, typeof(ShellViewModel).Assembly, typeof(Knx.Projects.CheckedProject).Assembly })
                Check(assembly.GetReferencedAssemblies().All(r => r.Name != "Knx.Simulation"));
        });
        foreach (Mode? mode in new Mode?[] { null,Mode.Link,Mode.BusMonitor })
        {
            Test($"{mode?.ToString() ?? "未连接"} · 模拟与捕获物理语义隔离", () =>
            {
                var workspace = new OfflineWorkspace(new SampleSource());
                var shell = new ShellViewModel(workspace, _ => true);
                if (mode != null)
                {
                    Check(workspace.Open(mode.Value,true,true));
                    workspace.Record(MonitorKind.Group,true);
                    workspace.Record(MonitorKind.Bus,true);
                    workspace.Advance(workspace.Current!,workspace.Remaining);
                }
                var counts = (workspace.Group.Count,workspace.Bus.Count,workspace.Tx,workspace.Rx);
                Check(!shell.Group.Events!.Visible && shell.Bus.Events == null);
                var d = Make();
                using var s = Start(d);
                var page = shell.Group.Events;
                page.Attach(s.EventStream,null);
                Write(s,d.Ports[0],1);
                Read(s,d.Ports[1]);
                page.Append(Events(s)); page.Detach(s.Run);
                Check(page.Count == 7 && counts == (workspace.Group.Count,workspace.Bus.Count,workspace.Tx,workspace.Rx));
                Check(page.Rows.All(x => x.Capture == null && x.Source == EventSource.虚拟设备));
                shell.Close();
            });
        }

        var port = new Probe();
        await using var online = new OnlineWorkspace(port,new(Transport.Usb,"memory"));
        online.Connect();
        var stream = await port.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!online.CanRecord(MonitorKind.Group)) await Task.Delay(2,limit.Token);
        online.Record(MonitorKind.Group,true);
        online.Record(MonitorKind.Bus,true);
        var group = new MonitorViewModel(online,MonitorKind.Group).Events!;
        var device = Make();
        using var simulation = new Simulator(Set(device),capacity:8);
        var frame = Convert.FromHexString("2900BCE011010A03010081");
        int total = 0;
        foreach (var stage in new[] { "关闭", "运行", "消费者停读", "溢出隔离", "停用后" })
        {
            if (stage == "运行")
            {
                group.Attach(simulation.EventStream,null);
                Write(simulation,device.Ports[0],1);
                group.Append(Events(simulation));
            }
            if (stage == "消费者停读")
            {
                Write(simulation,device.Ports[0],0);
                Write(simulation,device.Ports[0],1);
                Check(simulation.Pending == 8);
            }
            if (stage == "溢出隔离")
            {
                Reject(() => Read(simulation,device.Ports[1]));
                Check(simulation.Mode == RunState.故障);
            }
            if (stage == "停用后") { simulation.Dispose(); group.Detach(simulation.Run); }
            var start = Stopwatch.GetTimestamp();
            for (int i=0; i<100; i++)
            {
                stream.Deliver(LinkDirection.RX,RawFormat.cEMI,frame,0,frame.Length);
                total++;
            }
            while (online.Group.Appended != total || online.Bus.Appended != total) await Task.Delay(1,limit.Token);
            var elapsed = Stopwatch.GetElapsedTime(start);
            Test($"在线接口替身 · {stage} · 收报 100，实发 0", () =>
            {
                Check(port.Sends == 0 && online.Tx == 0 && online.Rx == total && online.Dropped == 0 &&
                    online.ParseErrors == 0 && online.Protocol.Count == 0 && stream.ManagementLoss == 0);
                Check(online.Bus.Visible().All(r => r.Capture.Input.Bytes.AsSpan().SequenceEqual(frame)));
                Check(group.Count == (stage == "关闭" ? 0 : 4));
            });
            Console.WriteLine($"隔离计量 {stage} · {elapsed.TotalMilliseconds:F3} ms · 累计 {total} · 扩展队列 {simulation.Pending} · 丢弃 {simulation.Lost}");
        }

        Test("调度内部异常仅隔离本实例，其他运行仍可收发模拟事件", () =>
        {
            var d = Make() with { DelayMs = 1 };
            using var bad = new Simulator(Set(d), start: DateTimeOffset.MaxValue);
            using var other = Start(d);
            Write(bad,d.Ports[0],1);
            Reject(() => bad.Advance(1));
            Check(bad.Mode == RunState.故障 && bad.Scheduled == 0 && bad.Pending == 0 && bad.Lost == 1);
            Write(other,d.Ports[0],1);
            other.Advance(1);
            Check(Events(other).Last() is { Kind: EventKind.模拟反馈, Value.Number: 1 });
        });
        Test("10001 条虚拟历史可追溯覆盖，清除后同运行旧消息仍拒绝", () =>
        {
            var d = Make();
            using var s = Start(d);
            Write(s,d.Ports[0],1);
            var rows = Events(s).ToList();
            var first = rows[0];
            for (int i=0; i<2500; i++)
            {
                Write(s,d.Ports[0],i%2);
                rows.AddRange(Events(s));
            }
            var page = new GroupEvents();
            page.Attach(s.EventStream,null);
            page.Append(rows.Take(10001).ToArray());
            Check(page.Count == 10000 && page.Overwritten == 1 && page.Rows[^1].Id.Sequence == 2);
            page.Clear.Execute(null);
            page.Append([first]);
            Check(page.Count == 0 && page.Rejected == 1);
        });
        Test("不同工程、因果运行、无效来源和空关联均不能进入群组历史", () =>
        {
            var d = Make();
            using var s = Start(d);
            Write(s,d.Ports[0],1);
            var row = Events(s)[1];
            var page = new GroupEvents();
            page.Attach(s.EventStream,null);
            page.Append([row with { Project = new(Guid.NewGuid(),1) }, row with { Cause = new(Guid.NewGuid(),1) },
                row with { Source = (EventSource)99 }, row with { Correlation = Guid.Empty }]);
            Check(page.Count == 0 && page.Rejected == 4);
        });
        Test("空配置冷启动无事件，无定时任务", () =>
        {
            using var s = Start();
            s.Advance(86400000);
            Check(s.ElapsedMs == 86400000 && s.Scheduled == 0 && s.Pending == 0);
        });
        Test("一次组写超过上限整体拒绝，不发生部分生效", () =>
        {
            var ds = Enumerable.Range(1,129).Select(i => Bind(Make(n:i),0,"1/2/3")).ToArray();
            using var s = Start(ds);
            Reject(() => s.WriteGroup("1/2/3","1.001",new(ValueKind.开关,1)));
            Check(ds.All(d => State(s,d,Channel.电源) == 0) && s.Pending == 0 && s.Scheduled == 0);
        });
    }
}
