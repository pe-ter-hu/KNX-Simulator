using System.Security.Cryptography;
using System.Text.Json;
using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.ViewModels;
using static Knx.Diagnostics.MonitorKind;
using static Knx.Diagnostics.ConfirmationStatus;

internal static partial class Program
{
    private static readonly (string Name, Func<Task> Test)[] Revisions =
    [
        ("F01 释放栅栏停群组，独占退出", () => Intent(Group, false)),
        ("F01 释放栅栏停群组，进入失败回退", () => Intent(Group, true)),
        ("F01 释放栅栏停总线及恢复故障", async () =>
        {
            await Intent(Bus, false);
            await Intent(Bus, true);
            await Intent(Group, true, failRestore: true);
        }),
        ("F01 群组停录后独占拔插、旧命令与重新开启", () => Intent(Group, false, unplug: true)),
        ("F02 截尾停止、当前查询及重存三轮", () => Truncated("停止")),
        ("F02 漏录尾确认、当前查询及重存三轮", () => Truncated("停录")),
        ("F02 暂停回放截取，随后读完再写入", () => Truncated("暂停")),
        ("F02 肯否互换及 16 种留存组合", Matrix),
        ("F02 完整唯一、双向歧义、方向九格和暂停显示", Complete),
        ("F02 清除、覆盖和旧版文件", Boundaries),
        ("F03 L01/L05 撤销与群组两种导出", RestoreDpt),
        ("F03 在线原序号与相对毫秒", () => ExportOnline(false)),
        ("F03 筛选后原序号和回放序号不同", () => ExportOnline(true)),
        ("S01 跨原会话同目标手选及重放", SourceScope),
        ("S02 原始模式、缺口提示及未知方向", Hints)
    ];

    private static async Task Intent(MonitorKind stop, bool reject, bool failRestore = false, bool unplug = false)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var p = new Port { HoldRelease = gate, FailEnter = reject };
        await using var w = p.Connect();
        await Until(() => w.Current != null);
        var link = w.Current!;
        var old = p.Stream;
        var page = new MonitorViewModel(w, stop);
        w.Record(Group, true);
        w.Record(Bus, true);
        p.FailRestore = failRestore;
        try
        {
            Check(w.RequestMode(link, Mode.BusMonitor, true));
            await p.Disposing.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Update();
            Check(w.Current == null && page.Recording && page.Record.CanExecute(null));
            page.Record.Execute(null);
            Check(!page.Recording && !page.Record.CanExecute(null));
        }
        finally { gate.TrySetResult(); }
        if (failRestore)
        {
            await Until(() => w.Status.State == ConnectionState.故障 && !w.Bus.Recording);
            Check(!w.Group.Recording && w.Current == null && p.Sends == 0);
            return;
        }
        if (!reject)
        {
            await Until(() => w.Current?.Mode == Mode.BusMonitor);
            if (unplug)
            {
                var before = w.Current;
                p.Removed.TrySetException(new IOException("拔插"));
                await Until(() => w.Current?.Mode == Mode.BusMonitor && w.Current != before);
            }
            Check(w.RequestMode(w.Current!, Mode.Link, true));
        }
        await Until(() => w.Current?.Mode == Mode.Link);
        Check(!w.RequestMode(link, Mode.BusMonitor, true));
        Check(!(await w.SendAsync(new(link, Service.组读, "1/2/3"))).Submitted);
        byte[] rx = Convert.FromHexString("2900BCE011010A03010081");
        old.Deliver(Direction.RX, RawFormat.cEMI, rx, 0, rx.Length);
        p.Stream.Deliver(Direction.RX, RawFormat.cEMI, rx, 0, rx.Length);
        await Until(() => (stop == Group ? w.Bus.Count : w.Group.Count) == 1);
        w.Change(w.Bus, () => { });
        Check(!page.Recording && page.Count == 0 && p.Sends == 0 && w.Rx == 1,
            $"停 {stop} 后群组/总线 {w.Group.Count}/{w.Bus.Count}，打开 {p.Opens}，发送 {p.Sends}");
        page.Update();
        page.Record.Execute(null);
        p.Stream.Deliver(Direction.RX, RawFormat.cEMI, rx, 0, rx.Length);
        await Until(() => w.Group.Count + w.Bus.Count == 3);
        Check(page.Count == 1 && w.Group.Recording && w.Bus.Recording && p.Sends == 0);
    }

    // 每个字符是一条真实输入。Q 请求、P/N 肯定/否定、X 无关业务。序号从 1 开始。
    private static MonitorRecord[] Series(string pattern, Direction tx = Direction.TX, Direction rx = Direction.RX)
    {
        var original = Samples().Bus.Visible();
        return pattern.Select((symbol, i) =>
        {
            var c = original[symbol == 'Q' ? 10 : symbol == 'X' ? 2 : 11].Capture;
            var input = c.Input with
            {
                RelativeMs = 100 * i, OriginalSequence = i + 1, Direction = symbol == 'Q' ? tx : rx,
                Bytes = symbol == 'N' ? c.Input.Bytes.SetItem(2, 0xBD) : c.Input.Bytes
            };
            var f = FrameDecoder.Decode(c with { Sequence = (ulong)i + 1, Input = input });
            return new MonitorRecord(f, SampleInterpretation.From(f, true), Bus, null);
        }).ToArray();
    }

    private static async Task<ReplayWorkspace> PlayFile(string path, MonitorRecord[]? rows = null)
    {
        if (rows != null) await new BusSnapshot(DateTimeOffset.Now, null, rows).SaveAsync(path);
        var r = new ReplayWorkspace(await BusHistory.OpenAsync(path));
        r.Record(Bus, true);
        r.Record(Group, true);
        r.Start();
        return r;
    }

    private static ConfirmationStatus Status(ReplayWorkspace r)
    {
        var request = r.Group.Visible().First(x => x.Frame.Kind == FrameKind.Request);
        var match = r.Bus.LinkedConfirmation(request, out var state);
        Check((match != null) == (state == 唯一关联));
        return state;
    }

    private static void Tick(ReplayWorkspace r, int ms = 100) =>
        Check(r.Advance(r.Current!, TimeSpan.FromMilliseconds(ms)));

    private static Task Truncated(string how) => FileCase(async path =>
    {
        var r = await PlayFile(path, Series("QPN"));
        Tick(r);
        Check(r.Bus.Count == 2);
        if (how == "停录") { r.Record(Bus, false); Tick(r); }
        else if (how == "停止") r.Stop();
        else r.Pause();
        var states = new List<ConfirmationStatus> { Status(r) };
        var cut = r.Bus.BusSnapshot(false);
        if (how == "暂停")
        {
            r.Resume();
            Tick(r);
            Check(Status(r) == 多个确认);
        }
        bool partial = true;
        for (int i = 0; i < 3; i++)
        {
            Check(await cut.SaveAsync(path) == 2);
            var next = await PlayFile(path);
            Tick(next);
            states.Add(Status(next));
            Check(next.Bus.Visible()[1].LinkResult == "链路肯定");
            partial &= next.Bus.Visible().All(row => row.PartialHistory);
            cut = next.Bus.BusSnapshot(false);
        }
        Check(partial && states.All(x => x == 证据不足), $"当前及三轮 {string.Join('/', states)}，部分标记 {partial}");
    });

    private static Task Matrix() => FileCase(async path =>
    {
        var errors = new List<string>();
        foreach (var sequence in new[] { "QPNX", "QNPX" })
        for (int mask = 1; mask < 16; mask += 2)
        {
            var rows = Series(sequence);
            var r = await PlayFile(path, rows);
            for (int k = 0; k < 4; k++)
            {
                r.Record(Bus, (mask & 1 << k) != 0);
                Tick(r, k == 0 ? 0 : 100);
                if (k == 1) _ = Status(r); // 覆盖已缓存候选后又漏尾的路径
            }
            var current = Status(r);
            var page = new MonitorViewModel(r, Group);
            page.Update();
            page.Selected = page.Rows[0];
            Check(!page.ConfirmationEvidence.Contains("→") || current == 唯一关联);
            await r.Bus.BusSnapshot(false).SaveAsync(path);
            var next = await PlayFile(path);
            Tick(next, 500);
            var saved = Status(next);
            Check(next.Bus.Visible().Select(x => x.Frame.RawHex).SequenceEqual(
                rows.Where((_, i) => (mask & 1 << i) != 0).Select(x => x.Frame.RawHex)));
            if (current == 唯一关联 || saved == 唯一关联 || (mask & 7) == 7 && (current != 多个确认 || saved != 多个确认))
                errors.Add($"{sequence}/{mask}={current}/{saved}");
        }
        Check(errors.Count == 0, string.Join("，", errors));
    });

    private static Task Complete() => FileCase(async path =>
    {
        foreach (var tx in Enum.GetValues<Direction>())
        foreach (var rx in Enum.GetValues<Direction>())
        {
            var r = await PlayFile(path, Series("QP", tx, rx));
            Tick(r);
            Check((Status(r) == 唯一关联) == (tx == Direction.TX && rx == Direction.RX));
        }
        foreach (var (pattern, expected) in new[] { ("QP", 唯一关联), ("QQP", 多个请求), ("QPNX", 多个确认) })
        {
            var r = await PlayFile(path, Series(pattern));
            r.Bus.Pause();
            Tick(r, 500);
            Check(Status(r) == expected && r.Bus.Visible().Count == 0);
            for (int i = 0; i < 3; i++)
            {
                await r.Bus.BusSnapshot(false).SaveAsync(path);
                r = await PlayFile(path);
                Tick(r, 500);
                Check(Status(r) == expected);
            }
        }
    });

    private static Task Boundaries() => FileCase(async path =>
    {
        var r = await PlayFile(path, Series("XQP"));
        Tick(r, 0);
        r.Bus.Clear();
        Tick(r, 200);
        Check(Status(r) != 唯一关联);
        var small = new MonitorBuffer(Bus, 2);
        foreach (var row in Series("XQP"))
        {
            small.SetRecording(true);
            small.Append(row.Frame, row.Interpretation);
        }
        Check(small.Overwritten == 1);
        await small.BusSnapshot(false).SaveAsync(path);
        var reread = await PlayFile(path);
        Tick(reread, 500);
        Check(Status(reread) == 证据不足);
        await new BusSnapshot(DateTimeOffset.Now, null, Series("QP")).SaveAsync(path);
        var bytes = File.ReadAllBytes(path);
        bytes[6] = 1;
        SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
        File.WriteAllBytes(path, bytes);
        var legacy = await PlayFile(path);
        Tick(legacy);
        Check(Status(legacy) == 证据不足 && legacy.Bus.Visible()[1].LinkResult == "链路肯定");
    });

    // 这些固定输入不含内嵌引号或换行，直接按真实 CSV 的带引号字段与 JSON 对照。
    private static async Task<Dictionary<string, string>[]> Fields(ReplayWorkspace r, string path, bool csv)
    {
        string output = path + (csv ? ".csv" : ".json");
        await r.Group.Snapshot(false).SaveAsync(output);
        if (csv)
        {
            var lines = File.ReadAllLines(output);
            var names = lines[0].Split(',');
            return lines.Skip(1).Select(line => names.Zip(line[1..^1].Split("\",\""))
                .ToDictionary(pair => pair.First, pair => pair.Second)).ToArray();
        }
        using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
        return doc.RootElement.GetProperty("记录").EnumerateArray().Select(row => row.EnumerateObject()
            .ToDictionary(field => field.Name, field => field.Value.GetString()!)).ToArray();
    }

    private static Task RestoreDpt() => FileCase(async path =>
    {
        await Samples().Bus.BusSnapshot(false).SaveAsync(path);
        var r = await PlayFile(path);
        Tick(r, 500);
        var group = new MonitorViewModel(r, Group);
        group.Update();
        var actual = new List<string>();
        foreach (int i in new[] { 0, 4 })
        {
            group.Selected = group.Rows[i];
            var initial = group.Selected.Record.Interpretation;
            Check(initial.DptSource == "样例索引");
            group.UseCount.Execute(null);
            Check(group.Selected!.Dpt == "5.010");
            group.UseDefault.Execute(null);
            var back = group.Selected!.Record.Interpretation;
            actual.Add(back.DptSource);
            Check(back.Dpt == initial.Dpt && back.Value == initial.Value && back.Candidates == initial.Candidates
                && back.IndexRevision == initial.IndexRevision && r.Bus.Visible()[i].Interpretation == initial);
        }
        foreach (bool csv in new[] { false, true })
        {
            var rows = await Fields(r, path, csv);
            foreach (int i in new[] { 0, 4 })
            {
                actual.Add(rows[i]["DPT来源"]);
                Check(rows[i]["索引版本"] == "L/R 样例 1" && rows[i]["原序号"] == (i + 1).ToString());
            }
        }
        Check(actual.All(x => x == "样例索引"), string.Join('/', actual));
    });

    private static Task ExportOnline(bool filter) => FileCase(async path =>
    {
        var p = new Port();
        await using (var w = p.Connect())
        {
            await Until(() => w.Current != null);
            w.Record(Bus, true);
            for (byte n = 1; n <= 3; n++)
                p.Stream.Deliver(Direction.RX, RawFormat.cEMI, [0x29,0,0xBC,0xE0,0x11,1,0x0A,n,1,0,0x81], 0, 11);
            await Until(() => w.Bus.Count == 3);
            w.Bus.Filter = new(Address: "1/2/3");
            await w.Bus.BusSnapshot(filter).SaveAsync(path);
        }
        var r = await PlayFile(path);
        Tick(r, 10000);
        var actual = new List<string>();
        foreach (bool csv in new[] { false, true })
        {
            var rows = await Fields(r, path, csv);
            Check(rows.Length == (filter ? 1 : 3));
            for (int i = 0; i < rows.Length; i++)
            {
                Check(rows[i]["序号"] == (i + 1).ToString() && rows[i]["来源"] == "Replay");
                actual.Add(rows[i]["原序号"] + "/" + rows[i]["原相对毫秒"]);
            }
        }
        Check(string.Join(",", actual) == (filter ? "3/,3/" : "1/,2/,3/,1/,2/,3/"), string.Join(",", actual));
    });

    private static Task SourceScope() => FileCase(async path =>
    {
        var a = Series("XX");
        var b = Series("XX");
        var r = await PlayFile(path, [.. a, .. b]);
        Tick(r, 500);
        Check(r.SetSampleDpt(r.Group.Visible()[0], "5.001"));
        Check(r.Group.Visible().Select(x => x.Interpretation.Dpt).SequenceEqual(["5.001","5.001","1.001","1.001"]));
        Check(r.Bus.Visible().All(x => x.Interpretation.Dpt == "1.001"));
        r.Start();
        Tick(r, 0);
        Check(r.Group.Visible()[0].Interpretation.Dpt == "1.001");
        Check(r.SetSampleDpt(r.Group.Visible()[0], "5.010"));
        Tick(r, 1000);
        Check(r.Group.Visible().Select(x => x.Interpretation.Dpt).SequenceEqual(["5.010","5.010","1.001","1.001"]));
    });

    private static Task Hints() => FileCase(async path =>
    {
        var p = new Port();
        await using var w = p.Connect();
        await Until(() => w.Current != null);
        Check(w.RequestMode(w.Current!, Mode.BusMonitor, true));
        await Until(() => w.Current?.Mode == Mode.BusMonitor);
        var live = new MonitorViewModel(w, Bus);
        Check(live.EmptyHint.Contains("原始总线"));
        var r = await PlayFile(path, Series("QP", Direction.Unknown));
        Tick(r, 0);
        var page = new MonitorViewModel(r, Bus);
        page.Update();
        Check(page.DisplayState.Contains("不完整") && page.Directions.Contains("未知"));
        Tick(r);
        page.Direction = "未知";
        Check(page.Rows.Single().Sequence == 1 && !page.DisplayState.Contains("不完整"));
        var sample = new MonitorViewModel(Samples(), Bus) { Repeat = "否" };
        Check(!sample.Rows.Any(x => x.Sequence == 15));
        sample.Repeat = "可信度受限";
        Check(sample.Rows.Single().Sequence == 15);
    });
}
