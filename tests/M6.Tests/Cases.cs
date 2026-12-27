using System.Text.Json;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.Projects;

internal static partial class Program
{
    private static OfflineWorkspace Start()
    {
        var w = new OfflineWorkspace(new SampleSource());
        Check(w.Open(Mode.Link, false, true));
        w.Record(MonitorKind.Bus, true);
        w.Record(MonitorKind.Group, true);
        return w;
    }

    private static async Task Cases()
    {
        int passed = 0;
        void Pass(string name) => Console.WriteLine($"通过 {++passed}  {name}");
        var path = FilePath("test.knxproj");
        var w = Start();
        var session = w.Current!;
        var projects = w.Projects;
        var before = File.ReadAllBytes(A);
        Check(w.Advance(session, 1) && w.Group.Visible()[0].Interpretation.TargetName == "—");
        Pass("无工程独立运行");
        Check(await projects.LoadAsync(Product));
        var catalog = projects.Current.Catalog!;
        Check(catalog.Devices.IsEmpty && catalog.Products.Single().Value is { Version: "3", Model: "T1" }
            && catalog.Programs.Single().Value is { Version: "7", Definitions.Count: 1, References.Count: 1 }
            && projects.Current.Index == null);
        Pass("独立产品定义、版本、无虚构设备");
        Check(await projects.LoadAsync(A));
        var a = projects.Current;
        var p = a.Project!;
        Check(p.Name == "甲" && p.Source == "a.knxproj" && p.Devices.Single().Address == 0x1101 &&
            p.Groups[0].Hierarchy == "楼层" && p.Groups[0].Display(p.Style) == "1/2/3" &&
            a.Index!.Source(0x1101) == "甲面板" && a.Index.Target(2563) == "甲灯" && a.Index.Target(2564) == "—");
        Pass("工程名称、设备、层级、组址、空名称");
        var binding = a.Objects.Single();
        Check(binding.Complete && binding.GroupIds.Length == 2 && binding.Application == "M-0001_A" &&
            a.Index!.Candidates(2564) == "1.001" && a.Index.Detail(2564)!.Evidence == "产品定义");
        Pass("工程设备经硬件、应用、对象引用取得候选");
        Check(w.Advance(session, 1));
        var first = w.Group.Visible()[1];
        Check(first.Interpretation is { Value: "开", DptSource: "工程索引" } &&
            first.Interpretation == w.Bus.Visible()[1].Interpretation);
        Pass("双页名称、DPT、解释来源");
        Check(await projects.LoadAsync(A));
        Check(a.Index!.Revision != projects.Current.Index!.Revision && p.Devices[0].Id == projects.Current.Project!.Devices[0].Id &&
            binding.Instance.Id == projects.Current.Objects[0].Instance.Id && before.SequenceEqual(File.ReadAllBytes(A)));
        Pass("重复打开身份稳定、版本更新、源文件未变");
        Check(await projects.LoadAsync(B) && w.Advance(session, 1));
        var b = w.Group.Visible()[2];
        Check(first == w.Group.Visible()[1] && b.Interpretation is { TargetName: "乙灯", Dpt: "冲突", Issue: "DPT冲突" }
            && b.Interpretation.Value.StartsWith("HEX") && b.Interpretation.Candidates == "1.001+5.001");
        Pass("同址跨工程、独立产品和工程候选冲突");
        Check(w.SetSampleDpt(b, "5.010") && w.Group.Visible()[1].Interpretation.Dpt == "5.010"
            && w.Bus.Visible()[1].Interpretation.Dpt == "1.001" && w.Bus.Visible()[2].Interpretation == b.Interpretation);
        Check(w.SetSampleDpt(first, null) && w.Group.Visible()[1] == first && w.Group.Visible()[2] == b);
        Pass("手选隔离与撤销，分别恢复原工程");
        projects.Clear();
        Check(w.Advance(session, 1) && w.Group.Visible()[3].Interpretation.Issue == "DPT缺失" &&
            w.Group.Visible()[1] == first && w.Current == session && w.Bus.Recording && w.Group.Recording && w.Tx == 0);
        Pass("卸载保留历史、会话和记录状态");
        foreach (string ext in new[] { ".json", ".csv" })
        {
            var file = FilePath("group" + ext);
            Check(await w.Group.Snapshot(false).SaveAsync(file) == 4);
            string text = File.ReadAllText(file);
            Check(text.Contains("甲灯") && text.Contains("乙灯") && text.Contains(first.Interpretation.IndexRevision)
                && text.Contains(b.Interpretation.IndexRevision) && text.Contains("开关对象"));
            if (ext == ".json")
            {
                using var doc = JsonDocument.Parse(text);
                Check(doc.RootElement.GetProperty("记录")[1].GetProperty("工程名称").GetString() == "甲");
            }
            Pass($"历史群组 {ext} 导出隔离");
        }
        var busFile = FilePath("mixed.knxbus");
        Check(await w.Bus.BusSnapshot(false).SaveAsync(busFile) == 4 && File.ReadAllBytes(busFile)[6] == 3);
        var history = await BusHistory.OpenAsync(busFile);
        foreach (var (original, saved) in w.Bus.Visible().Zip(history.Rows))
            Check(original.Interpretation == saved.Interpretation && original.Capture.CapturedAt == saved.Capture.CapturedAt &&
                original.Frame.RawHex == saved.Frame.RawHex && original.Confirmation == saved.Confirmation);
        Pass("总线 v3 混合工程逐条读回、原始证据一致");
        var play = new ReplayWorkspace(history);
        play.Record(MonitorKind.Group, true);
        play.Record(MonitorKind.Bus, true);
        play.Start();
        Check(play.Advance(play.Current!, TimeSpan.FromSeconds(1)));
        var replay = play.Group.Visible()[1];
        Check(play.SetSampleDpt(replay, "5.010") && play.SetSampleDpt(replay, null) &&
            play.Group.Visible()[1].Interpretation == first.Interpretation && play.Current!.Capabilities.GroupWrite == Support.No);
        Check(await play.Bus.BusSnapshot(false).SaveAsync(busFile) == 4 &&
            (await BusHistory.OpenAsync(busFile)).Rows[2].Interpretation == b.Interpretation);
        Pass("历史撤销与再保存、回放禁发");

        Fixture.Project(path, "", device: false, groups: false);
        Check(await projects.LoadAsync(path) && projects.Current.Project is { Devices.Length: 0, Groups.Length: 0 });
        Pass("空工程");
        Fixture.Project(path, "无", groups: false);
        Check(await projects.LoadAsync(path) && projects.Current.Project!.Devices.Length == 1 &&
            projects.Current.Warnings.Any(x => x.Contains("未找到组地址")) && !projects.Current.Objects[0].Complete);
        Pass("无组地址、产品和引用缺失");
        foreach (string style in new[] { "Free", "TwoLevel" })
        {
            Fixture.Project(path, "样例", style: style);
            Check(await projects.LoadAsync(path) && projects.Current.Index!.Detail(2563)!.Display ==
                (style == "Free" ? "2563" : "1/515"));
            Pass($"数值地址与 {style} 显示");
        }
        Fixture.Project(path, "甲", extra: """<GroupAddress Id="G3" Address="2563" Name="另名"/>""");
        Check(await projects.LoadAsync(path) && projects.Current.Index!.Target(2563) == "—"
            && projects.Current.Index.Detail(2563)!.Problem == "组地址冲突");
        Pass("地址冲突不覆盖");
        Fixture.Project(path, "甲", extra: """<GroupAddress Id="G3" Address="2565" Name="甲灯"/>""",
            second: """<ComObjectInstanceRef RefId="O-2_R-2" Links="GA-1 GA-2"/>""");
        Check(await projects.LoadAsync(path) && projects.Current.Index!.Target(2565) == "甲灯"
            && projects.Current.Objects.Length == 2 && projects.Current.Objects.All(o => o.GroupIds.Length == 2)
            && projects.Current.Index.Detail(2564)!.Problem == "对象引用证据不足");
        Pass("重名、多对多及不完整对象不强配");
        foreach (var (type, issue) in new[] { ("DPST-5-1", "DPT位宽不符"), ("DPST-9-1", "DPT不支持"), ("", "DPT缺失") })
        {
            Fixture.Project(path, "值", type, device: false);
            var test = Start();
            Check(await test.Projects.LoadAsync(path) && test.Advance(test.Current!, 2));
            var result = test.Group.Visible()[1].Interpretation;
            Check(result.Value.StartsWith("HEX") && result.Issue == issue);
            Pass(issue + " 保留 HEX");
        }
        var mismatch = FilePath("width.knxprod");
        Fixture.Product(mismatch, size: "1 Byte");
        Check(await projects.LoadAsync(A) && await projects.LoadAsync(mismatch) &&
            projects.Current.Index!.Detail(2563)!.Problem == "对象位宽不符");
        Pass("产品声明位宽与 DPT 不符");
        var active = projects.Current;
        async Task Reject(string name)
        {
            try { await projects.LoadAsync(path); throw new Exception("意外接受 " + name); }
            catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or IOException) { }
            Check(ReferenceEquals(projects.Current, active));
            Pass(name + " 保留原索引");
        }
        File.WriteAllBytes(path, before[..^12]);
        await Reject("截断");
        var data = before.ToArray();
        int central = data.AsSpan().IndexOf("PK\x01\x02"u8);
        data[central + 16] ^= 1;
        File.WriteAllBytes(path, data);
        await Reject("CRC 损坏");
        data = before.ToArray();
        data[6] |= 1;
        data[central + 8] |= 1;
        File.WriteAllBytes(path, data);
        await Reject("ZIP 加密标记");
        foreach (var (name, content) in new[]
        {
            ("格式版本", Fixture.Xml("", "23")), ("异常 XML", "<KNX>"),
            ("禁止 DTD", """<!DOCTYPE KNX [<!ENTITY test "data">]>""" + Fixture.Xml("&test;")),
            ("深度超限", Fixture.Xml(string.Concat(Enumerable.Repeat("<x>", 70)) + string.Concat(Enumerable.Repeat("</x>", 70)))),
            ("保护声明", Fixture.Xml("""<Project Id="P-0001"><ProjectInformation ProjectPassword="test"/></Project>""")),
            ("展开比例", new string('A', 300000))
        })
        {
            Fixture.Zip(path, ("P-0001/project.xml", content));
            await Reject(name);
        }
        foreach (string name in new[] { "../越界", "/根目录", "P-0001.zip" })
        {
            File.Copy(A, path, true);
            using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
                zip.CreateEntry(name);
            await Reject(name);
        }
        Fixture.Zip(path, Enumerable.Range(0, 1025).Select(i => (i.ToString(), "")).ToArray());
        await Reject("文件数量超限");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try { await projects.LoadAsync(A, stop.Token); throw new Exception("未取消"); }
        catch (OperationCanceledException) { Check(ReferenceEquals(active, projects.Current)); }
        Pass("外部取消");
        foreach (var mode in new[] { "慢任务迟到", "中途取消", "卸载中断" })
        {
            var barrier = new BarrierProgress();
            var slow = projects.LoadAsync(A, progress: barrier);
            try
            {
                await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if (mode == "慢任务迟到") Check(await projects.LoadAsync(B));
                else if (mode == "中途取消") projects.Cancel();
                else projects.Clear();
            }
            finally { barrier.Release.Set(); }
            Check(!await slow && projects.Current.Project?.Name == (mode == "卸载中断" ? null : "乙"));
            Pass(mode);
        }
        var jobs = Enumerable.Range(0, 16).Select(i => projects.LoadAsync(i % 2 == 0 ? A : B)).ToArray();
        await Task.WhenAll(jobs);
        Check(jobs[^1].Result && projects.Current.Project?.Name == "乙");
        Pass("连续加载 16 次");
        await Online(false);
        Pass("模拟在线切换、计数及零发送");
        Console.WriteLine($"M6 文件与联动专项 {passed}/{passed}，合成及模拟。");
    }

    private sealed class BarrierProgress : IProgress<int>
    {
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();
        public void Report(int value)
        {
            if (value != 100) return;
            Arrived.TrySetResult();
            if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
        }
    }
}
