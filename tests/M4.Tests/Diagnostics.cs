using System.Text;
using System.Text.Json;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.ViewModels;

namespace M4.Tests;

internal static partial class Program
{
    private static void RegisterDiagnostics()
    {
        Add("M4-04 暂停冻结、停止不补录、恢复和清除分账", Controls);
        Add("M4-04 默认万条容量、暂停覆盖及独立计数", Capacity);
        Add("M4-05 捕获键定位、确认、异常、筛选隐藏和入队丢弃", Locate);
        Tests.Add(("M4-06 逐条核对 JSON、快照内解释和筛选条件", JsonSnapshot));
        Tests.Add(("M4-06 CSV 引号、换行、公式前缀与空结果", CsvSnapshot));
        Tests.Add(("M4-06 写入失败及取消不覆盖目标文件", FailedExport));
        Tests.Add(("M4-06 输出流停滞且界面未刷新时两页仍接收", StalledOutput));
    }

    private static void Controls()
    {
        var w = Samples(3);
        var g = w.Group;
        var frozen = g.Visible();
        g.Pause();
        g.Filter = new("1/2/3", "组写", "RX");
        w.Advance(w.Current!, 6);
        Check(ReferenceEquals(g.Visible(), frozen) && g.Count == 9 && w.Received == 9 && w.Bus.Count == 9);
        var all = g.Snapshot(false);
        var filtered = g.Snapshot(true);
        w.Record(MonitorKind.Group, false);
        w.Advance(w.Current!, 6);
        w.Record(MonitorKind.Group, true);
        w.Advance(w.Current!, 1);
        g.Resume();
        Check(g.Visible().Select(r => r.Capture.Sequence).SequenceEqual(new ulong[] { 3, 4, 16 }));
        g.Clear();
        Check(w.Received == 16 && w.Bus.Count == 16 && g.Recording && g.Count == 0 && g.Appended == 0);
        Check(all.Rows.Count() == 9 && filtered.Paused && filtered.Rows.Count() == 2);
    }

    private static void Capacity()
    {
        var w = Samples(1);
        var g = w.Group;
        var row = g.Visible()[0];
        void Append(ulong n) => g.Append(row.Frame with { Capture = row.Capture with { Sequence = n } }, row.Interpretation);
        for (ulong i = 2; i <= 10_000; i++) Append(i);
        Check(g.Overwritten == 0);
        g.Pause();
        var before = g.Snapshot(false);
        for (ulong i = 10_001; i <= 10_500; i++) Append(i);
        Check(g.Visible()[0].Capture.Sequence == 1 && g.CoveredWhilePaused == 500);
        Check(g.Snapshot(false).Retained[0].Capture.Sequence == 501 && before.Retained[0].Capture.Sequence == 1);
        g.Resume();
        Check(g.Appended == g.Count + g.Overwritten && g.LastResumeLoss == 500 && w.Bus.Count == 1);
        Check(g.Visible()[^1].Capture.Sequence == 10_500 && w.Dropped == 0);
    }

    private static void Locate()
    {
        var w = Samples();
        var key = w.Group.Visible()[4].Capture.Key;
        Check(GroupLocator.Locate(w, "5").Key == key);
        Check(GroupLocator.Locate(w, $"{key.SessionId}/5").Key == key);
        Check(GroupLocator.Locate(w, $"{Guid.NewGuid()}/5").Key == null);
        Check(GroupLocator.Locate(w, "15").Detail.Contains("长度不足"));
        Check(GroupLocator.Locate(w, "12").Detail.Contains("链路肯定"));
        w.Group.Filter = new(Keyword: "无匹配");
        Check(GroupLocator.Locate(w, "5").Detail.Contains("筛选隐藏"));
        foreach (string invalid in new[] { "0", "-1", "1/2/3", "xyz", "99" })
            Check(GroupLocator.Locate(w, invalid).Key == null);
        var overflow = new OfflineWorkspace(new SampleSource(), inputCapacity: 2);
        Check(overflow.Open(Mode.Link, true, true) && overflow.Advance(overflow.Current!, 5));
        Check(GroupLocator.Locate(overflow, "4").Detail.Contains("入队时丢弃"));
    }

    private static async Task JsonSnapshot()
    {
        var w = Samples();
        var original = w.Group.Visible();
        var all = w.Group.Snapshot(false);
        w.Group.Filter = new("1/2/6", "组写", "RX", "冲突");
        var subset = w.Group.Snapshot(true);
        w.Group.Filter = new();
        Check(w.SetSampleDpt(original[6], "5.001"));
        var updated = w.Group.Snapshot(false);
        w.Group.Clear();
        w.End();
        foreach (var snapshot in new[] { all, subset, updated })
        {
            using var stream = new MemoryStream();
            var count = await snapshot.WriteAsync(stream, false);
            using var doc = JsonDocument.Parse(stream.ToArray());
            var json = doc.RootElement;
            Check(count == (snapshot == subset ? 1 : 12) && json.GetProperty("导出条数").GetInt32() == count);
            var entries = json.GetProperty("记录");
            int i = 0;
            foreach (var r in snapshot.Rows)
            {
                string Field(string key) => entries[i].GetProperty(key).GetString()!;
                Check(Field("会话") == r.Capture.Session.SessionId.ToString() && Field("序号") == r.Capture.Sequence.ToString());
                Check(Field("原始HEX") == r.Frame.RawHex && Field("实收长度") == r.Capture.RawLength.ToString());
                Check(Field("服务") == r.Frame.Service.ToString() && Field("解析值") == r.Interpretation.Value);
                Check(Field("源状态") == "已提供" && Field("物理ACK状态") == "接口未提供");
                if (r.Capture.Sequence == 7)
                {
                    Check(Field("解析值") == (snapshot == updated ? "50.2%" : "HEX 80"));
                    Check(Field("索引候选") == "5.001+5.010" && Field("追加时诊断") == "DPT冲突");
                }
                i++;
            }
        }
    }

    private static async Task CsvSnapshot()
    {
        var w = Samples(1);
        var row = w.Group.Visible()[0];
        w.Group.Clear();
        w.Group.Append(row.Frame, row.Interpretation with { TargetName = " =A1,\"本文\"\n换行" });
        using var data = new MemoryStream();
        Check(await w.Group.Snapshot(false).WriteAsync(data, true) == 1);
        string text = Encoding.UTF8.GetString(data.ToArray());
        Check(text.StartsWith('\uFEFF') && text.Contains("\"' =A1,\"\"本文\"\"\n换行\""));
        w.Group.Filter = new(Keyword: "空结果");
        using var empty = new MemoryStream();
        Check(await w.Group.Snapshot(true).WriteAsync(empty, true) == 0);
        Check(Encoding.UTF8.GetString(empty.ToArray()).TrimEnd().Split('\n').Length == 1);
    }

    private static async Task FailedExport()
    {
        var w = Samples();
        var snapshot = w.Group.Snapshot(false);
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string target = Path.Combine(dir, "记录.json");
            File.WriteAllText(target, "已有记录");
            try { await snapshot.SaveAsync(target, new CancellationToken(true)); Check(false); }
            catch (OperationCanceledException) { }
            Check(File.ReadAllText(target) == "已有记录");
            string invalid = Directory.CreateDirectory(Path.Combine(dir, "目录.csv")).FullName;
            try { await snapshot.SaveAsync(invalid); Check(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Check(w.Group.Count == 12 && !Directory.EnumerateFiles(dir, "*.tmp").Any());
            Check(await snapshot.SaveAsync(target) == 12);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(target));
            Check(doc.RootElement.GetProperty("导出条数").GetInt32() == 12);
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class HeldStream : MemoryStream
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            Started.TrySetResult();
            await Resume.Task.WaitAsync(token);
            await base.WriteAsync(buffer, token);
        }
    }

    private static async Task StalledOutput()
    {
        var links = new Links();
        await using var w = new OnlineWorkspace(links, new(Transport.Usb, "模拟"));
        w.Connect();
        await Until(() => w.Current != null);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        var page = new MonitorViewModel(w, MonitorKind.Group);
        links.Input();
        await Until(() => w.Group.Count == 1);
        page.Update();
        page.Pause.Execute(null);
        var snapshot = w.Group.Snapshot(false);
        using var data = new HeldStream();
        var writer = Task.Run(() => snapshot.WriteAsync(data, false));
        try
        {
            await data.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Keyword = "永不命中";
            for (int i = 0; i < 512; i++) links.Input();
            await Until(() => w.Group.Count == 513 && w.Bus.Count == 513);
            Check(w.Parsed == 513 && w.Rx == 513 && w.Dropped == 0 && page.Rows.Count == 1 && !writer.IsCompleted);
            page.Pause.Execute(null);
            Check(page.Rows.Count == 0 && w.Bus.Visible().Count == 513);
            page.Reset.Execute(null);
            Check(page.Rows.Count == 513 && !writer.IsCompleted);
        }
        finally { data.Resume.TrySetResult(); }
        Check(await writer == 1);
    }
}
