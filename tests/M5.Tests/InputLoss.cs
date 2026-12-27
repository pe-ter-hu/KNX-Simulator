using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.ViewModels;
using static Knx.Diagnostics.ConfirmationStatus;
using static Knx.Diagnostics.MonitorKind;

internal static partial class Program
{
    private static readonly (string Name, Func<Task> Test)[] InputCases =
    [
        ("F02 离线 2 QPN 尾弃及三轮重存", () => Tail("QPN", 2)),
        ("F02 离线 2 QNP 尾弃及三轮重存", () => Tail("QNP", 2)),
        ("F02 离线 64 QPN 尾弃及三轮重存", () => Tail("QPN", 64)),
        ("F02 离线 64 QNP 尾弃及三轮重存", () => Tail("QNP", 64)),
        ("F02 缓存命中后再丢弃，快照前后独立", AfterQuery),
        ("F02 在线 2 锁内溢出、断开及三轮重存", () => OnlineTail(2)),
        ("F02 在线 2048 锁内溢出、断开及三轮重存", () => OnlineTail(2048)),
        ("F02 在线丢弃后未排空即截取，清除后重新计数", PendingLoss),
        ("F02 无丢弃唯一及多确认对照", NoLoss),
        ("F04 同接口新会话，容量 2", () => Independent(2, false)),
        ("F04 异接口新会话，容量 2", () => Independent(2, true)),
        ("F04 同接口新会话，容量 10000", () => Independent(10000, false)),
        ("F04 异接口新会话，容量 10000", () => Independent(10000, true)),
        ("F04 旧会话仍受保护，交替查询与清除边界", RetainedGap)
    ];

    private sealed class BatchSource(Sample[] rows) : ISampleSource
    {
        public IReadOnlyList<Sample> Load(Mode mode, bool withIndex) => rows;
    }

    private static OfflineWorkspace WithQueue(string pattern, int capacity)
    {
        var inputs = Series(pattern).Select(x => x.Capture.Input).ToArray();
        var w = new OfflineWorkspace(new BatchSource(inputs), inputCapacity: capacity);
        Check(w.Open(Mode.Link, true, true));
        w.Record(Bus, true);
        w.Record(Group, true);
        return w;
    }

    private static ConfirmationStatus Query(MonitorBuffer buffer, MonitorRecord request)
    {
        var match = buffer.LinkedConfirmation(request, out var result);
        Check((result == 唯一关联) == (match != null));
        return result;
    }

    private static Task Tail(string order, int capacity) => FileCase(async path =>
    {
        string pattern = new string('X', capacity - 2) + order;
        var w = WithQueue(pattern, capacity);
        Check(w.Advance(w.Current!, pattern.Length));
        Check(w.Received == capacity + 1 && w.Tx == 1 && w.Rx == capacity && w.Bus.Count == capacity &&
            w.Dropped == 1 && w.Loss.Single().First == (ulong)capacity + 1 && w.Loss.Single().Last == w.Loss.Single().First);
        var request = w.Group.Visible().Single(row => row.Frame.Kind == FrameKind.Request);
        var state = Query(w.Bus, request);
        var group = new MonitorViewModel(w, Group);
        group.Update();
        group.Selected = group.Rows.Single(x => x.Sequence == request.Capture.Sequence);
        bool detail = !group.ConfirmationEvidence.Contains("→") && group.ConfirmationEvidence.Contains("不足");
        var cut = w.Bus.BusSnapshot(false);
        w.End();
        Check(w.Dropped == 1 && w.Bus.Count == capacity);
        var expected = Series(pattern).Take(capacity).ToArray();
        var states = new List<ConfirmationStatus> { state };
        bool partial = cut.Incomplete;
        for (int pass = 0; pass < 3; pass++)
        {
            Check(await cut.SaveAsync(path) == capacity);
            var r = await PlayFile(path);
            Tick(r, 10000);
            states.Add(Status(r));
            var rows = r.Bus.Visible();
            Check(rows.Count == capacity && rows.Zip(expected).All(pair =>
                pair.First.Original.Input.Bytes.SequenceEqual(pair.Second.Capture.Input.Bytes) &&
                pair.First.LinkResult == pair.Second.LinkResult));
            Check(rows[^1].LinkResult == (order[1] == 'P' ? "链路肯定" : "链路否定"));
            partial &= rows.All(x => x.PartialHistory) && new MonitorViewModel(r, Bus).DisplayState.Contains("不完整");
            cut = r.Bus.BusSnapshot(false);
        }
        Check(detail && partial && states.All(x => x == 证据不足),
            $"丢弃 {w.Dropped}，当前及三轮 {string.Join('/', states)}，部分 {partial}");
    });

    private static Task AfterQuery() => FileCase(async path =>
    {
        var w = WithQueue("QPXXN", 2);
        Check(w.Advance(w.Current!, 2));
        var req = w.Group.Visible()[0];
        Check(Query(w.Bus, req) == 唯一关联 && Query(w.Bus, req) == 唯一关联);
        var before = w.Bus.BusSnapshot(false);
        Check(w.Advance(w.Current!, 3) && w.Dropped == 1);
        var after = w.Bus.BusSnapshot(false);
        await before.SaveAsync(path);
        var first = await PlayFile(path);
        Tick(first);
        Check(Status(first) == 唯一关联 && !before.Incomplete);
        var now = Query(w.Bus, req);
        w.Bus.Clear();
        await after.SaveAsync(path);
        var last = await PlayFile(path);
        Tick(last, 500);
        Check(now == 证据不足 && Status(last) == 证据不足 && after.Incomplete && w.Dropped == 1,
            $"缓存后丢弃，当前 {now}，重开 {Status(last)}");
    });

    private static Task OnlineTail(int capacity) => FileCase(async path =>
    {
        var p = new Port();
        await using var w = new OnlineWorkspace(p, new(Transport.Usb, "usb"), capacity);
        w.Connect();
        await Until(() => w.Current != null);
        w.Record(Bus, true);
        byte[] data = Convert.FromHexString("2900BCE011010A03010081");
        w.Change(w.Bus, () =>
        {
            for (int i = 0; i <= capacity; i++)
                p.Stream.Deliver(Direction.RX, RawFormat.cEMI, data, 0, data.Length);
        });
        await Until(() => w.Bus.Count == capacity);
        var active = w.Bus.BusSnapshot(false);
        await w.DisposeAsync();
        Check(w.Rx == capacity + 1 && w.Parsed == capacity && w.Dropped == 1 && w.ParseErrors == 0 &&
            w.CompletedSessions.Single().Dropped == 1 && w.Loss.Single().Last == (ulong)capacity + 1 &&
            w.Loss.Single().First == (ulong)capacity + 1 && p.Sends == 0);
        var cut = w.Bus.BusSnapshot(false);
        bool partial = active.Incomplete && cut.Incomplete;
        for (int pass = 0; pass < 3; pass++)
        {
            Check(await cut.SaveAsync(path) == capacity);
            var r = await PlayFile(path);
            while (r.Received < capacity) Tick(r, 60000);
            var rows = r.Bus.Visible();
            Check(rows.Count == capacity && rows.All(x => x.Original.Input.Bytes.SequenceEqual(data)) &&
                rows[^1].Original.Sequence == (ulong)capacity && r.Dropped == 0);
            partial &= rows.All(x => x.PartialHistory) && new MonitorViewModel(r, Bus).DisplayState.Contains("不完整");
            cut = r.Bus.BusSnapshot(false);
        }
        Check(partial, $"RX {w.Rx}，入队丢弃 {w.Dropped}，断开后读回 {capacity}，部分 {partial}");
    });

    private static Task PendingLoss() => FileCase(async path =>
    {
        var p = new Port();
        await using var w = new OnlineWorkspace(p, new(Transport.Usb, "usb"), 2);
        w.Connect();
        await Until(() => w.Current != null);
        w.Record(Bus, true);
        byte[] data = Convert.FromHexString("2900BCE011010A03010081");
        void Deliver() => p.Stream.Deliver(Direction.RX, RawFormat.cEMI, data, 0, data.Length);
        Deliver();
        await Until(() => w.Bus.Count == 1);
        var before = w.Bus.BusSnapshot(false);
        BusSnapshot? during = null;
        w.Change(w.Bus, () =>
        {
            Deliver();
            Deliver();
            Deliver();
            during = w.Bus.BusSnapshot(false);
        });
        w.Change(w.Bus, w.Bus.Clear);
        Deliver();
        await Until(() => w.Bus.Count == 1);
        Check(w.Dropped == 1 && !before.Incomplete && !w.Bus.Incomplete);
        Check(await during!.SaveAsync(path) == 1);
        var r = await PlayFile(path);
        Tick(r);
        Check(during.Incomplete && r.Bus.Visible().Single().PartialHistory, "等候排空时漏标已知丢弃");
    });

    private static Task NoLoss() => FileCase(async path =>
    {
        foreach (var order in new[] { "QP", "QN", "QPN", "QNP" })
        {
            var w = WithQueue(order, order.Length);
            Check(w.Advance(w.Current!, order.Length) && w.Dropped == 0 && w.Loss.Count == 0);
            var expected = order.Length == 2 ? 唯一关联 : 多个确认;
            Check(Query(w.Bus, w.Group.Visible()[0]) == expected);
            await w.Bus.BusSnapshot(false).SaveAsync(path);
            var r = await PlayFile(path);
            Tick(r, 500);
            Check(Status(r) == expected && !r.Bus.Incomplete);
        }
    });

    private static void AddRows(MonitorBuffer b, IEnumerable<MonitorRecord> rows, bool on)
    {
        b.SetRecording(on);
        foreach (var row in rows) b.Append(row.Frame, row.Interpretation);
    }

    private static Task Independent(int capacity, bool other)
    {
        foreach (bool skip in new[] { false, true })
        {
            var b = new MonitorBuffer(Bus, capacity);
            var a = Series("XX");
            var pair = Series("QP");
            if (other)
            {
                var session = pair[0].Capture.Session with { InterfaceId = "L2" };
                pair = pair.Select(x => x with { Frame = x.Frame with { Capture = x.Capture with { Session = session } } }).ToArray();
            }
            AddRows(b, [a[0]], true);
            AddRows(b, [a[1]], !skip);
            AddRows(b, pair, true);
            Check(b.Count == Math.Min(capacity, skip ? 3 : 4));
            if (capacity == 2) Check(b.Visible().All(x => x.Capture.Session == pair[0].Capture.Session));
            var result = Query(b, pair[0]);
            Check(result == 唯一关联 && b.LinkedConfirmation(pair[0])?.Capture == pair[1].Capture,
                $"A 漏录 {skip}，覆盖 {b.Overwritten}，B {result}");
            if (skip) Check(b.BusSnapshot(false).Incomplete == (capacity == 10000));
        }
        return Task.CompletedTask;
    }

    private static Task RetainedGap()
    {
        var b = new MonitorBuffer(Bus);
        var a = Series("QPN");
        AddRows(b, a.Take(2), true);
        Check(Query(b, a[0]) == 唯一关联);
        AddRows(b, [a[2]], false);
        Check(Query(b, a[0]) == 证据不足);
        var pair = Series("QN");
        AddRows(b, pair, true);
        for (int i = 0; i < 3; i++)
        {
            Check(Query(b, a[0]) == 证据不足);
            Check(Query(b, pair[0]) == 唯一关联);
        }
        Check(b.Count == 4 && b.BusSnapshot(false).Incomplete);
        b.Clear();
        AddRows(b, Series("QP"), true);
        Check(Query(b, b.Visible()[0]) == 唯一关联);
        return Task.CompletedTask;
    }
}
