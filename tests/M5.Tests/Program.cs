using System.Diagnostics;
using System.Runtime.CompilerServices;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

internal static partial class Program
{
    private static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string message = "")
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(2, timeout.Token);
    }

    private sealed class Port : IExclusiveProvider
    {
        public int Sends, Opens, Releases;
        public TaskCompletionSource? HoldRelease;
        public readonly TaskCompletionSource Disposing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FailEnter = false, FailRestore = false;
        public Capabilities Link = Capabilities.ForSample(Mode.Link) with
        {
            GroupRead = Support.Yes, GroupWrite = Support.Yes, RawBusFrames = Support.Yes, CanRestoreMode = Support.Yes
        };
        public Capabilities Raw = Capabilities.ForSample(Mode.BusMonitor) with { CanRestoreMode = Support.Yes };
        public LinkStream Stream = null!;
        public TaskCompletionSource Removed = null!;
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("usb", "模拟 USB")];
        public ILinkAdapter Create(LinkOptions options) => new Device(this, false);
        public ILinkAdapter CreateMonitor(LinkOptions options, Session link) => new Device(this, true);
        public OnlineWorkspace Connect()
        {
            var w = new OnlineWorkspace(this, new(Transport.Usb, "usb"), retryDelay: TimeSpan.FromMilliseconds(20));
            w.Connect();
            return w;
        }
    }

    private sealed class Device(Port port, bool exclusive) : ILinkAdapter
    {
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token)
        {
            port.Opens++;
            if (exclusive ? port.FailEnter : port.FailRestore) throw new IOException("模拟模式拒绝");
            return Task.FromResult(new LinkProfile("usb", exclusive ? port.Raw : port.Link, "模拟握手"));
        }

        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            port.Stream = stream;
            port.Removed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return port.Removed.Task.WaitAsync(token);
        }

        public Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
        {
            port.Sends++;
            var bytes = request.Claim(port.Stream);
            port.Stream.Deliver(Direction.TX, RawFormat.cEMI, bytes.AsSpan(), 0, bytes.Length);
            return Task.FromResult(new SendResult(true, "模拟", true));
        }
        public ValueTask DisposeAsync()
        {
            if (++port.Releases == 1 && port.HoldRelease is { } gate)
            {
                port.Disposing.TrySetResult();
                return new(gate.Task);
            }
            return ValueTask.CompletedTask;
        }
    }

    private static async Task Main(string[] args)
    {
        if (args.Contains("--soak")) { await Load(true); return; }
        (string Name, Func<Task> Test)[] cases =
        [
            ("L/R、受限字段与独立短帧", Evidence),
            ("TP1 短确认与异常分类", ShortFrames),
            ("能力未知、不支持与打开后降级", CapabilitiesCheck),
            ("独占确认、禁发、拔插及恢复", Exclusive),
            ("进入失败恢复与恢复失败关闭", Fallback),
            ("诊断筛选、定位、手选与暂停隔离", Filters),
            ("全量、筛选、重入和逐字节留存", RoundTrip),
            ("取消、空文件、损坏、版本及写失败", InvalidFiles),
            ("历史节拍、暂停、停止及过期回调", Timing),
            ("在线权限、封装 TX 回放与旧命令", NoSend),
            ("会话来源隔离及双向唯一", Association),
            ("双页持续追加、覆盖与并发快照", () => Load(false))
        ];
        cases = args.Contains("--input-loss") ? InputCases :
            args.Contains("--review") ? Revisions : [.. cases, .. Revisions, .. InputCases];
        int passed = 0;
        foreach (var test in cases)
        {
            try { await test.Test().WaitAsync(TimeSpan.FromSeconds(45)); }
            catch (Exception error)
            {
                Console.Error.WriteLine($"失败  {test.Name} · {error}");
                continue;
            }
            passed++;
            Console.WriteLine("通过  " + test.Name);
        }
        Console.WriteLine($"M5 总线专项 {passed}/{cases.Length}，未接硬件。");
        if (passed != cases.Length) Environment.ExitCode = 1;
    }

    // 旁路仅做软件级输入、捕获和双页核对，不将 T1、刷新或文件写入当作 T2。
    private static async Task Load(bool sustained)
    {
        var port = new Port();
        await using var w = port.Connect();
        await Until(() => w.Current != null);
        w.Record(MonitorKind.Bus, true);
        w.Record(MonitorKind.Group, true);
        var bytes = Convert.FromHexString("2900BCE011010A03010081");
        var sw = Stopwatch.StartNew();
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.knxbus");
        long memory = GC.GetTotalMemory(true);
        double maxLate = 0;
        int late = 0;
        Task<int>? save = null;
        try
        {
            for (int i = 1; i <= 30000; i++)
            {
                if (sustained)
                {
                    double wait = 20 * i - sw.Elapsed.TotalMilliseconds;
                    if (wait >= 1) await Task.Delay((int)wait);
                    double drift = sw.Elapsed.TotalMilliseconds - 20 * i;
                    maxLate = Math.Max(maxLate, drift);
                    if (drift >= 20) late++;
                }
                bytes[^1] = (byte)(0x80 | i % 2);
                port.Stream.Deliver(Direction.RX, RawFormat.cEMI, bytes, 0, bytes.Length);
                if (i % 500 == 0)
                {
                    await Until(() => w.Group.Appended == i);
                    var bus = w.Bus.Visible();
                    var group = w.Group.Visible();
                    for (int j = 0; j < 500; j++)
                    {
                        var capture = bus[bus.Count - 500 + j].Capture;
                        int n = i - 499 + j;
                        Check(capture.Sequence == (ulong)n && capture.Input.Bytes[^1] == (0x80 | n % 2)
                            && ReferenceEquals(capture, group[group.Count - 500 + j].Capture));
                    }
                    if (i == 10000) save = w.Bus.BusSnapshot(false).SaveAsync(path);
                    if (i % 5000 == 0) Console.WriteLine($"{sw.Elapsed.TotalSeconds:F2}s 输入 {i}，覆盖 {w.Bus.Overwritten}，入队丢弃 {w.Dropped}");
                }
            }
            Console.WriteLine($"输入结束 {sw.Elapsed.TotalSeconds:F3}s，RX {w.Rx}，解析 {w.Parsed}，解析异常 {w.ParseErrors}，入队丢弃 {w.Dropped}");
            Check(await save! == 10000 && (await BusHistory.OpenAsync(path)).Rows.Count == 10000);
            Check(w.Parsed == 30000 && w.Rx == 30000 && w.Dropped == 0 && w.ParseErrors == 0);
            foreach (var b in new[] { w.Bus, w.Group })
                Check(b.Count == 10000 && b.Appended == 30000 && b.Overwritten == 20000 &&
                    b.Visible()[0].Capture.Sequence == 20001 && b.Visible()[^1].Capture.Sequence == 30000);
            Console.WriteLine($"通过  双页 30000，队列 2048，耗时 {sw.Elapsed.TotalSeconds:F2}s，调度迟到≥20ms {late}，最大 {maxLate:F2}ms，托管堆 {memory} → {GC.GetTotalMemory(true)} B，文件 {new FileInfo(path).Length} B");
        }
        finally { File.Delete(path); }
    }
}
