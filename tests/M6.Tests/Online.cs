using System.Diagnostics;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

internal static partial class Program
{
    private sealed class Port : ILinkProvider, ILinkAdapter
    {
        public int Sends;
        private readonly TaskCompletionSource<LinkStream> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<LinkStream> Ready => _ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("usb", "模拟")];
        public ILinkAdapter Create(LinkOptions options) => this;
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) =>
            Task.FromResult(new LinkProfile("模拟", Capabilities.ForSample(Mode.Link) with
            { GroupRead = Support.Yes, GroupWrite = Support.Yes }, "M6"));
        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            _ready.SetResult(stream);
            return Task.Delay(Timeout.Infinite, token);
        }
        public Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
        {
            Sends++;
            throw new InvalidOperationException("工程操作不得发送。");
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task Online(bool soak)
    {
        var port = new Port();
        await using var w = new OnlineWorkspace(port, new(Transport.Usb, "usb"));
        w.Connect();
        var stream = await port.Ready;
        await WaitForRecording(w);
        var session = w.Current;
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        var bytes = Convert.FromHexString("2900BCE011010A03010081");
        void Input() => stream.Deliver(Direction.RX, RawFormat.cEMI, bytes, 0, bytes.Length);
        async Task Wait(int n)
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (w.Group.Appended != n) await Task.Delay(2, stop.Token);
        }
        var projects = w.Projects;
        Check(await projects.LoadAsync(A));
        int count = soak ? 30000 : 1000;
        double late = 0;
        int delayed = 0;
        var times = new List<double>();
        var clock = Stopwatch.StartNew();
        async Task Switch(string file)
        {
            var start = Stopwatch.GetTimestamp();
            Check(await projects.LoadAsync(file));
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        Task pending = Task.CompletedTask;
        for (int i = 1; i <= count; i++)
        {
            if (soak)
            {
                double ms = 20 * i - clock.Elapsed.TotalMilliseconds;
                if (ms >= 1) await Task.Delay((int)ms);
                double delta = clock.Elapsed.TotalMilliseconds - 20 * i;
                if (delta >= 20) delayed++;
                late = Math.Max(late, delta);
            }
            Input();
            if (i % 500 == 250)
            {
                await pending;
                pending = Switch(i % 1000 == 250 ? B : A);
            }
            if (i % 500 == 0)
            {
                await pending;
                await Wait(i);
                var bus = w.Bus.Visible().TakeLast(500).ToArray();
                var group = w.Group.Visible().TakeLast(500).ToArray();
                for (int j = 0; j < 500; j++)
                {
                    var r = bus[j];
                    var info = r.Interpretation;
                    Check(r.Capture.Sequence == (ulong)(i - 499 + j) && ReferenceEquals(group[j].Capture, r.Capture));
                    Check(info == group[j].Interpretation && r.Capture.Input.Bytes.SequenceEqual(bytes));
                    Check(info.TargetName == info.Project!.Name + "灯" &&
                        info.Dpt == (info.Project.Name == "甲" ? "1.001" : "5.001"));
                }
                if (soak) Check(bus[0].Interpretation.Project!.Name != bus[^1].Interpretation.Project!.Name);
                if (i % 5000 == 0) Console.WriteLine($"{clock.Elapsed.TotalSeconds:F3}s 输入 {i}，解析 {w.Parsed}，丢弃 {w.Dropped}");
            }
        }
        Check(session == w.Current && w.Tx == 0 && port.Sends == 0 && w.Rx == count && w.Parsed == count &&
            w.ParseErrors == 0 && w.Dropped == 0);
        foreach (var buffer in new[] { w.Bus, w.Group })
            Check(buffer.Recording && buffer.Count == Math.Min(count, 10000) && buffer.Overwritten == count - buffer.Count);
        Console.WriteLine($"输入 {w.Rx} 解析 {w.Parsed} 异常 {w.ParseErrors} 丢弃 {w.Dropped} 双页各覆盖 {w.Bus.Overwritten} 留存 {w.Bus.Count} 发送 {port.Sends}，" +
            $"切换 {times.Count} 次 耗时最小/平均/最大 {times.Min():F3}/{times.Average():F3}/{times.Max():F3}ms，迟到≥20ms {delayed} 最大 {late:F3}ms");
    }
}
