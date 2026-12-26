using System.Diagnostics;
using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.ViewModels;

namespace M4.Tests;

// 只调用首轮已有入口。此文件与 Program 中的一行注册可直接复制到 c9b2095 对照。
internal static partial class Program
{
    private sealed class ReplayInputs(Sample[] rows) : ISampleSource
    {
        public IReadOnlyList<Sample> Load(Mode mode, bool withIndex) => rows;
    }

    private static void RegisterConfirmationReview()
    {
        var inputs = new SampleSource().Load(Mode.Link, true);
        var req = inputs.Single(x => x.InputId == "L11");
        var con = inputs.Single(x => x.InputId == "L12");
        var other = inputs.Single(x => x.InputId == "L10");
        var negative = con with { Bytes = con.Bytes.SetItem(2, (byte)0xBD) };

        Add("M4-F01 重复请求不得共用一条确认", () =>
        {
            var w = Pair(3, req, req, con);
            var rows = w.Group.Visible();
            Check(rows.Count == 2 && w.Bus.Count == 3 && w.Bus.Errors == 0 && w.Tx == 2 && w.Rx == 1);
            Check(rows[0].Frame.RawHex == rows[1].Frame.RawHex && rows[0].Capture.Key != rows[1].Capture.Key);
            Check(w.Bus.Visible().All(r => r.Capture.Input.CorrelationId == "REQ-01"));
            var a = Detail(w, 1);
            var b = Detail(w, 2);
            Console.WriteLine($"重复请求的两条详情  #1 {a}  #2 {b}");
            Check(rows.All(r => w.Bus.LinkedConfirmation(r) == null) && Unlinked(a) && Unlinked(b));
        });
        Add("M4-F01 一请求多确认，肯定和否定都保留", () =>
        {
            var w = Pair(4, req, con, con, negative);
            Check(w.Bus.Visible().Select(r => r.LinkResult).Skip(1).SequenceEqual(["链路肯定", "链路肯定", "链路否定"]));
            Check(w.Group.Count == 1 && w.Bus.Errors == 1);
            NoLink(w, 1);
        });
        Add("M4-F01 群组停录漏掉竞争请求，总线筛选与冻结不能遮挡歧义", () =>
        {
            var w = Pair(1, req, req, con);
            w.Record(MonitorKind.Group, false);
            w.Bus.Filter = new(Direction: "RX");
            w.Bus.Pause();
            Check(w.Advance(w.Current!, 2));
            Check(w.Bus.Visible().Count == 0 && w.Bus.Count == 3 && w.Group.Count == 1);
            NoLink(w, 1);
            w.Bus.Resume();
            Check(w.Bus.Visible().Count == 1);
            NoLink(w, 1);
        });
        Add("M4-F01 同号但目标、APDU 或先后顺序不符合时排除", () =>
        {
            var w = Pair(7, con, req, req with { Bytes = req.Bytes.SetItem(7, (byte)4) },
                con with { Bytes = con.Bytes.SetItem(10, (byte)0x80) }, other, negative, req);
            Check(Detail(w, 2).Contains("总线 #6 · 链路否定"));
            NoLink(w, 3);
            NoLink(w, 7);
            Check(w.Bus.Count == 7 && w.Group.Count == 3);
        });
        Add("M4-F01 空白关联号不构成证据", () =>
        {
            foreach (string id in new[] { "", "  " })
                NoLink(Pair(2, req with { CorrelationId = id }, con with { CorrelationId = id }), 1);
        });

        foreach (var tx in new[] { Direction.TX, Direction.RX, Direction.Unknown })
        foreach (var rx in new[] { Direction.RX, Direction.TX, Direction.Unknown })
        {
            Add($"M4-F02 请求 {tx} / 确认 {rx}", () =>
            {
                var w = Pair(2, req with { Direction = tx }, con with { Direction = rx });
                var bus = w.Bus.Visible();
                Check(bus.Count == 2 && bus[0].Capture.Input.Direction == tx && bus[1].Capture.Input.Direction == rx);
                Check(bus[0].Capture.Input.Bytes.SequenceEqual(req.Bytes) && bus[1].Capture.Input.Bytes.SequenceEqual(con.Bytes));
                Check(bus[1].LinkResult == "链路肯定" && bus[1].Capture.Input.CorrelationId == "REQ-01");
                var text = Detail(w, 1);
                Console.WriteLine($"方向对照  {tx}/{rx}  {text}");
                if (tx == Direction.TX && rx == Direction.RX)
                    Check(w.Bus.LinkedConfirmation(w.Group.Visible()[0]) == bus[1] && text.Contains("REQ-01 → 总线 #2 · 链路肯定"));
                else NoLink(w, 1);
            });
        }
        Add("M4-F02 同号确认方向相互矛盾，异常帧自身字段仍可查", () =>
        {
            var w = Pair(3, req, con, negative with { Direction = Direction.TX });
            NoLink(w, 1);
            Check(w.Bus.Visible()[2].LinkResult == "链路否定");
        });
        Add("M4-S03 请求先覆盖，随后确认也覆盖，群组选择仍在", () =>
        {
            var w = Pair(2, 2, [req, con, other, other]);
            var row = w.Group.Visible().Single();
            Check(w.Bus.LinkedConfirmation(row)?.Capture.Sequence == 2);
            Check(w.Advance(w.Current!, 1) && w.Bus.Overwritten == 1 && w.Bus.Visible()[0].LinkResult == "链路肯定");
            NoLink(w, 1);
            Check(w.Advance(w.Current!, 1) && w.Bus.Overwritten == 2 && w.Group.Overwritten == 0);
            Check(w.Group.Visible().Single() == row && w.Bus.LinkedConfirmation(row) == null);
        });
        Add("M4-S03 重复请求先覆盖，不因只剩后一条而改判", () =>
        {
            var w = Pair(3, 2, [req, req, con]);
            Check(w.Bus.Overwritten == 1 && w.Group.Count == 2);
            NoLink(w, 1);
            NoLink(w, 2);
        });
        Add("M4-S03 旧请求覆盖不影响其他关联号，停录遗漏同号前缀则待查", () =>
        {
            var w = Pair(4, 2, [req, con, req with { CorrelationId = "B" }, con with { CorrelationId = "B" }]);
            Check(w.Bus.Overwritten == 2 && w.Bus.LinkedConfirmation(w.Group.Visible()[1])?.Capture.Sequence == 4);
            var partial = Pair(0, req, req, con);
            partial.Record(MonitorKind.Bus, false);
            Check(partial.Advance(partial.Current!, 1));
            partial.Record(MonitorKind.Bus, true);
            Check(partial.Advance(partial.Current!, 2));
            NoLink(partial, 1);
            NoLink(partial, 2);
        });
        Add("M4-S03 已关联后清除总线，不能用迟到确认重建旧关联", () =>
        {
            var w = Pair(2, req, con, con);
            var page = new MonitorViewModel(w, MonitorKind.Group);
            page.Update();
            page.Selected = page.Rows.Single();
            Check(page.ConfirmationEvidence.Contains("总线 #2"));
            w.Bus.Clear();
            Check(Unlinked(page.ConfirmationEvidence));
            Check(w.Advance(w.Current!, 1) && w.Group.Count == 1 && w.Bus.Count == 1);
            Check(Unlinked(page.ConfirmationEvidence) && page.Selected != null);
            NoLink(w, 1);
        });
        Add("M4-S03 清除后新请求仍可关联，旧请求不能复用新确认", () =>
        {
            var w = Pair(2, req, con, req, con);
            w.Bus.Clear();
            w.Bus.Clear();
            Check(w.Advance(w.Current!, 2) && w.Group.Count == 2 && w.Bus.Count == 2);
            NoLink(w, 1);
            Check(Detail(w, 3).Contains("REQ-01 → 总线 #4 · 链路肯定"));
        });
        Add("M4-S03 总线停录漏请求、漏确认或中间证据", () =>
        {
            foreach (int skipped in new[] { 0, 1, 2 })
            {
                var w = Pair(skipped, req, other, con);
                w.Record(MonitorKind.Bus, false);
                Check(w.Advance(w.Current!, 1));
                w.Record(MonitorKind.Bus, true);
                if (w.Remaining > 0) Check(w.Advance(w.Current!, w.Remaining));
                Check(w.Received == 3 && w.Bus.Count == 2 && w.Group.Count == 1);
                NoLink(w, 1);
            }
        });
        Add("M4-S03 不同会话及接口的同号同值记录相互独立", () =>
        {
            var w = Pair(1, req, con);
            var first = w.Group.Visible().Single();
            var second = Pair(2, req, con);
            var foreign = second.Bus.Visible();
            foreach (var row in foreign) w.Bus.Append(row.Frame, row.Interpretation);
            Check(w.Bus.LinkedConfirmation(first) == null);
            Check(w.Bus.LinkedConfirmation(second.Group.Visible()[0])?.Capture.Key == foreign[1].Capture.Key);
            var alias = w.Current! with { InterfaceId = "其他接口" };
            var fake = foreign[1].Frame with { Capture = foreign[1].Capture with { Session = alias } };
            w.Bus.Append(fake, foreign[1].Interpretation);
            Check(w.Bus.LinkedConfirmation(first) == null);
            Check(w.Advance(w.Current!, 1));
            Check(w.Bus.LinkedConfirmation(first)?.Capture.Key == new CaptureKey("L", w.Current!.SessionId, 2));
        });
        Add("M4-S03 受限或无值的链路字段不得认定", () =>
        {
            var original = Pair(2, req, con).Bus.Visible()[1];
            foreach (var field in new Field<bool>[] { new(null, Availability.已提供), new(true, Availability.可信度受限) })
            {
                var w = Pair(1, req);
                var frame = original.Frame with { Capture = original.Capture with { Session = w.Current! }, LinkConfirmation = field };
                w.Bus.Append(frame, original.Interpretation);
                NoLink(w, 1);
            }
        });
        Add("M4-S03 清除总线后通知仍在选中的群组详情", () =>
        {
            var w = Pair(2, req, con);
            var shell = new ShellViewModel(w, _ => false);
            shell.Group.Update();
            shell.Group.Selected = shell.Group.Rows.Single();
            string rendered = shell.Group.ConfirmationEvidence;
            Check(rendered.Contains("总线 #2"));
            shell.Group.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is "" or nameof(MonitorViewModel.ConfirmationEvidence))
                    rendered = shell.Group.ConfirmationEvidence;
            };
            shell.ActiveTab = 1;
            shell.Bus.Clear.Execute(null);
            shell.ActiveTab = 0;
            Check(Unlinked(rendered) && shell.Group.Selected?.Sequence == 1 && w.Group.Count == 1);
        });
        Add("M4-S01 区分未确认、双向歧义、方向异常与缺失证据", () =>
        {
            Check(Detail(Pair(1, req), 1).Contains("未确认"));
            Check(Detail(Pair(3, req, req, con), 2).Contains("多个请求"));
            Check(Detail(Pair(3, req, con, con), 1).Contains("多个确认"));
            Check(Detail(Pair(2, req, con with { Direction = Direction.Unknown }), 1).Contains("方向异常"));
            var w = Pair(2, req, con);
            w.Bus.Clear();
            Check(Detail(w, 1).Contains("证据不足"));
        });
        Add("M4-S02 万条留存、重复查询及追加后结果失效", () => ConfirmationLoad(req, con, other));
    }

    private static OfflineWorkspace Pair(int count, params Sample[] rows) => Pair(count, 10_000, rows);

    private static OfflineWorkspace Pair(int count, int capacity, Sample[] rows)
    {
        var w = new OfflineWorkspace(new ReplayInputs(rows), capacity, Math.Max(64, rows.Length));
        Check(w.Open(Mode.Link, true, true));
        w.Record(MonitorKind.Bus, true);
        w.Record(MonitorKind.Group, true);
        if (count > 0) Check(w.Advance(w.Current!, count));
        return w;
    }

    private static string Detail(OfflineWorkspace w, ulong sequence)
    {
        var page = new MonitorViewModel(w, MonitorKind.Group);
        page.Update();
        page.Selected = page.Rows.Single(r => r.Sequence == sequence);
        return page.ConfirmationEvidence;
    }

    private static bool Unlinked(string text) => !text.Contains("→ 总线") &&
        !text.Contains("链路肯定") && !text.Contains("链路否定");

    private static void NoLink(OfflineWorkspace w, ulong sequence)
    {
        var row = w.Group.Visible().Single(r => r.Capture.Sequence == sequence);
        Check(w.Bus.LinkedConfirmation(row) == null && Unlinked(Detail(w, sequence)));
    }

    private static void ConfirmationLoad(Sample req, Sample con, Sample filler)
    {
        var rows = Enumerable.Repeat(filler, 10_001).ToArray();
        rows[0] = req;
        rows[1] = req with { CorrelationId = "B" };
        rows[9997] = con with { CorrelationId = "B" };
        rows[9998] = rows[10_000] = con;
        var w = Pair(9999, rows);
        var group = w.Group.Visible();
        var row = group[0];
        Check(w.Advance(w.Current!, 1) && w.Bus.Count == 10_000);
        for (int i = 0; i < 32; i++) Check(w.Bus.LinkedConfirmation(row)?.Capture.Sequence == 9999);
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 256; i++) Check(w.Bus.LinkedConfirmation(row)?.Capture.Sequence == 9999);
        timer.Stop();
        Console.WriteLine($"万条总线留存，固定请求连续查询 256 次 {timer.Elapsed.TotalMilliseconds:F3} ms");
        timer.Restart();
        for (int i = 0; i < 256; i++)
            Check(w.Bus.LinkedConfirmation(group[i % 2])?.Capture.Sequence == (i % 2 == 0 ? 9999UL : 9998UL));
        timer.Stop();
        Console.WriteLine($"万条总线留存，交替请求连续查询 256 次 {timer.Elapsed.TotalMilliseconds:F3} ms");
        Check(w.Advance(w.Current!, 1) && w.Bus.Overwritten == 1 && w.Bus.LinkedConfirmation(row) == null);
        Check(w.Bus.LinkedConfirmation(group[1])?.Capture.Sequence == 9998);
    }
}
