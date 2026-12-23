using System.Collections.Immutable;
using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;

internal static partial class Program
{
    private static int _passed, _failed;

    private static int Main()
    {
        using var sockets = new SocketObserver();
        Run("逐行比对 20 × 20 列断言及原始字节", AllColumns);
        Run("输入独立性、变异字节、表头重排、缺少控制字节", Mutations);
        Run("未载入、停止再开、重复开始与双页独立性", Recording);
        Run("暂停、延迟筛选、清除与停止后恢复", Freeze);
        Run("路由、组合查询、无工程、受限字段隔离", Interpretation);
        Run("F02-A～D 模拟独占、失效回退、旧会话与旧修订", Sessions);
        Run("缓存边界、暂停期间覆盖、丢弃独立计数", Capacity);
        Run("命令、冻结选择、列设置与筛选互不干扰", ViewCommands);
        Run("捕获键、暂停覆盖、清除与恢复", Selection);
        Run("载入确认、会话回退、带参与离线解释", ViewSessions);
        Run("两种视图全部可绑定列、异常与时间差", Columns);
        Run("M2-F01 总线关键词与群组手选、撤销时序隔离", BusKeywords);
        Run("M2-F02 前序 L、反复载入 R、直接 R 退出", ReturnAfterReload);
        Run("M2-F02 取消、失效、结束会话和过期快照", ExclusiveTransitions);
        Run("M2-S01 重选后清理旧覆盖提示", Reselect);
        Run("M2-S02 受限地址只供数值诊断", LimitedNames);
        Run("M2-S04 万行视图复用与重解释失效", RowReuse);
        Run("M2-F02 离线禁发与 M2-S03 能力来源", () => OfflineBoundary(sockets));
        Console.WriteLine($"共 {_passed + _failed} 项，通过 {_passed} 项，失败 {_failed} 项。");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try { test(); _passed++; Console.WriteLine($"通过  {name}"); }
        catch (Exception e) { _failed++; Console.Error.WriteLine($"失败  {name}\n{e}"); }
    }

    private static void Equal<T>(T expected, T actual, string at = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{at} 预期 {expected}，实际 {actual}");
    }

    private static OfflineWorkspace Start(Mode mode = Mode.Link, bool indexed = true)
    {
        var w = new OfflineWorkspace(new SampleSource());
        Equal(true, w.Open(mode, indexed, true));
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        return w;
    }

    private static void Feed(OfflineWorkspace w, int count = int.MaxValue) =>
        Equal(true, w.Advance(w.Current!, count));

    private static string Ids(MonitorBuffer page) =>
        string.Join(" ", page.Visible().Select(r => r.Capture.Input.InputId));

    private static string[] Csv => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "cases.csv"));

    private static void AllColumns()
    {
        var lines = Csv;
        var headers = lines[0].Split(',');
        Equal(21, lines.Length);
        Equal(30, headers.Length);
        int comparisons = 0;
        foreach (Mode mode in Enum.GetValues<Mode>())
        {
            var w = Start(mode);
            Feed(w);
            bool link = mode == Mode.Link;
            Equal(link ? (16, 15, 1, 12, 16, 3L, 2L) : (4, 4, 0, 0, 4, 0L, 1L),
                (w.Received, w.Rx, w.Tx, w.Group.Count, w.Bus.Count, w.Group.Errors, w.Bus.Errors));
            Equal(0L, w.Dropped + w.Group.Overwritten + w.Bus.Overwritten);
            Equal(link ? "L01 L02 L03 L04 L05 L06 L07 L08 L09 L11 L13 L16" : "", Ids(w.Group));
            var rows = w.Group.Visible().ToDictionary(x => x.Capture.Key);
            foreach (var b in w.Bus.Visible())
            {
                var c = b.Capture;
                var f = b.Frame;
                var session = c.Session;
                var g = rows.GetValueOrDefault(c.Key);
                var cells = lines[(link ? 0 : 16) + (int)c.Sequence].Split(',');
                Equal(cells[0], c.Input.InputId);
                Equal(cells[6], f.RawHex, cells[0]);
                Equal(true, c.T0 <= f.T1 && c.Frequency > 0);
                Equal(true, ReferenceEquals(w.Current, session));
                Equal(true, g == null || ReferenceEquals(g.Frame, f));
                Equal(f.Source.State, f.Destination.State);
                Equal(f.Source.State, f.Priority.State);
                Equal(f.Source.State, f.HopCount.State);
                string diagnostic = f.Error != "" ? f.Error :
                    g?.Abnormal == true ? g.Issue : b.Interpretation.Note;
                string[] actual = [c.RawLength.ToString(), b.Source, b.Target, f.Service.ToString(),
                    g == null ? "否" : "是", g?.Interpretation.Value ?? "", b.FrameType, b.Repeat,
                    b.Confirmation, diagnostic, f.Status.ToString(), f.Source.State.ToString(),
                    f.Priority.Text, f.HopCount.Text, f.Repeated.State.ToString(), b.LinkResult,
                    b.PhysicalAck, session.Origin.ToString(), session.Mode.ToString(), session.Snapshot];
                for (int i = 0; i < actual.Length; i++, comparisons++)
                    Equal(cells[i + 10], actual[i], cells[0] + " " + headers[i + 10]);
            }
        }
        Equal(400, comparisons);
    }

    private static void Mutations()
    {
        var source = new SampleSource();
        var inputs = source.Load(Mode.Link, true);
        var onlyInputs = string.Join("\n", Csv.Select(line => string.Join(",", line.Split(',').Take(10).Reverse())));
        var again = SampleSource.Read(new StringReader(onlyInputs), Mode.Link, true);
        Equal(16, again.Count);
        for (int i = 0; i < inputs.Count; i++)
            Equal(inputs[i], again[i] with { Bytes = inputs[i].Bytes });
        Equal(true, inputs.Zip(again).All(p => p.First.Bytes.SequenceEqual(p.Second.Bytes)));
        var w = Start();
        Feed(w);
        var capture = w.Bus.Visible()[2].Capture;
        Frame Change(ImmutableArray<byte> bytes) => SampleDecoder.Decode(capture with
            { Input = capture.Input with { Bytes = bytes, InputId = "无编号依赖" } });
        var raw = capture.Input.Bytes;
        Equal("开", SampleInterpretation.From(Change(raw.SetItem(10, 0x81)), true).Value);
        Equal(Service.组响应, Change(raw.SetItem(10, 0x41)).Service);
        Equal(true, Change(raw.SetItem(2, 0x9C)).Repeated.Value);
        Equal(Availability.解析失败, Change([0x29, 0x00]).Repeated.State);
        Equal(null, Change([0x29, 0x00]).Repeated.Value);
        Equal(false, Change(raw.RemoveAt(10)).IsGroup);
        var r = Start(Mode.BusMonitor);
        Feed(r);
        var damaged = r.Bus.Visible()[2].Capture;
        Equal(ParseStatus.完整, SampleDecoder.Decode(damaged with
            { Input = damaged.Input with { Bytes = damaged.Input.Bytes.SetItem(8, 0x3B) } }).Status);
    }
}
