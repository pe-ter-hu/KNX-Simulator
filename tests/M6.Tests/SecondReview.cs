using System.Xml.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

internal static partial class Program
{
    private static async Task SecondReview()
    {
        await ReviewProbes();
        if (Environment.ExitCode != 0) throw new InvalidOperationException("复现对照未通过。");
        int count = 11;
        void Pass(string name) => Console.WriteLine($"修订通过 {++count}  {name}");
        string path = FilePath("review.knxproj");
        var session = new ProjectSession();
        Fixture.Project(path, "空", device: false, groups: false);
        Check(await session.LoadAsync(path) && session.Current.Project is { Devices.Length: 0, Groups.Length: 0 });
        Fixture.Project(path, "单设备", groups: false);
        Check(await session.LoadAsync(path) && session.Current.Project is { Devices.Length: 1, Groups.Length: 0 });
        Pass("F01 合法空安装与无组地址安装");
        await OnlineFailure(path);
        Pass("F01 在线失败保留会话、记录和版本，随后可成功切换");
        Fixture.Project(path, "甲", second: """<ComObjectInstanceRef RefId="M-0001_A_O-1_R-1" Links="GA-1"/>""");
        var old = session.Current;
        try { await session.LoadAsync(path); throw new Exception("不应重复解析别名"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("别名") && session.Current == old); }
        Pass("S01 长短别名缺少实例 ID 时拒绝");
        EditXml(path, "/0.xml", root =>
        {
            int n = 0;
            foreach (var o in root.Descendants(root.Name.Namespace + "ComObjectInstanceRef"))
                o.SetAttributeValue("Id", $"实例{++n}");
        });
        Check(await session.LoadAsync(Product) && await session.LoadAsync(path));
        Check(session.Current.Objects.Length == 2 && session.Current.Objects.All(o => o.Complete) &&
            session.Current.Objects.Select(o => o.Instance.Id).Distinct().Count() == 2);
        Pass("S01 不同显式 ID 的合法多实例");
        Fixture.Project(path, "甲", "");
        EditXml(path, "/0.xml", root => root.Descendants(root.Name.Namespace + "ComObjectInstanceRef")
            .Single().SetAttributeValue("RefId", "M-0001_A_O-1_R-1"));
        Check(await session.LoadAsync(path) && session.Current.Objects.Single() is
            { Complete: true, Instance.Id: "O-1_R-1", Instance.Reference: "M-0001_A_O-1_R-1" });
        Pass("S01 单独长引用保留原值及设备内身份");

        Fixture.Project(path, "乙", "");
        Embed(path, "8");
        session.Clear();
        Check(await session.LoadAsync(path) && !session.Current.Objects.Single().Complete &&
            session.Current.Index!.Detail(2563)!.Problem.Contains("不足") && session.Current.Warnings.Length > 0);
        Pass("F02 缺少外部关联不能凭对象简称认定应用");
        string same = FilePath("same.knxprod");
        Fixture.Product(same, "DPST-5-1", "1 Byte");
        EditXml(same, "_A.xml", root => root.Descendants(root.Name.Namespace + "ApplicationProgram")
            .Single().SetAttributeValue("ApplicationVersion", "8"));
        for (int i = 0; i < 3; i++)
        {
            Check(await session.LoadAsync(Product) && !session.Current.Objects.Single().Complete &&
                session.Current.Index!.Candidates(2563) == "1.001+5.001");
            Check(await session.LoadAsync(same) && session.Current.Objects.Single().Complete &&
                session.Current.Index!.Candidates(2563) == "5.001" && session.Current.Index.Detail(2563)!.Problem == "");
        }
        Pass("F02 三次替换独立产品，冲突与一致状态互相恢复");
        Fixture.Project(path, "乙", "");
        Embed(path, "8", hardware: true);
        var embedded = Start();
        Check(await embedded.Projects.LoadAsync(Product) && await embedded.Projects.LoadAsync(path) &&
            embedded.Projects.Current.Objects.Single().Complete && embedded.Advance(embedded.Current!, 2));
        Check(embedded.Group.Visible()[1].Interpretation is { Dpt: "5.001", Value: "HEX 00 41", Issue: "DPT位宽不符" });
        Pass("F02 完整内嵌硬件链优先于外部版本");
        EditXml(path, "Hardware.xml", root => root.Descendants(root.Name.Namespace + "Hardware2Program").Remove());
        Check(await session.LoadAsync(path) && !session.Current.Objects.Single().Complete &&
            session.Current.Warnings.Any(x => x.Contains("不完整")));
        Pass("F02 部分硬件链不跨文件拼接");
        Fixture.Project(path, "乙", "");
        Embed(path, "8", type: "DPST-1-1", size: "1 Bit");
        var equalDpt = Start();
        Check(await equalDpt.Projects.LoadAsync(Product) && await equalDpt.Projects.LoadAsync(path) &&
            equalDpt.Advance(equalDpt.Current!, 2));
        Check(equalDpt.Group.Visible()[1].Interpretation is { Dpt: "冲突", Candidates: "1.001", Value: "HEX 00 41" });
        Pass("F02 版本不同而子型一致也拒绝确定解释");
        await ConflictHistory(path);
        Pass("F02 同址手选、撤销、两页历史、CSV、JSON、v3 连续重存");

        Fixture.Project(path, "密码键盘");
        var mixed = Start();
        Check(await mixed.Projects.LoadAsync(A) && mixed.Advance(mixed.Current!, 1));
        Check(await mixed.Projects.LoadAsync(path) && mixed.Advance(mixed.Current!, 1));
        mixed.Projects.Clear();
        Check(mixed.Advance(mixed.Current!, 1));
        var file = FilePath("mixed.knxbus");
        Check(await mixed.Bus.BusSnapshot(false).SaveAsync(file) == 3);
        var read = await BusHistory.OpenAsync(file);
        Check(read.Rows.Select(x => x.Interpretation.Project?.Name).SequenceEqual(["甲", "密码键盘", null]) &&
            read.Rows.Select(x => x.Frame.RawHex).SequenceEqual(mixed.Bus.Visible().Select(x => x.Frame.RawHex)));
        Pass("F03 甲、密码键盘、卸载后各一帧完整保存");
        await ProtectedExport(path);
        Pass("F03 合成敏感标记、异常写入及原文件保护");
        await Legacy(path);
        Pass("F03 v1、v2、v3 缺口、原序号及历史禁发");
        Console.WriteLine($"M6 第二轮新增 {count}/{count}，合计 {42 + count} 组 M6 回归。");
    }

    private static async Task OnlineFailure(string path)
    {
        var port = new Port();
        await using var w = new OnlineWorkspace(port, new(Transport.Usb, "usb"));
        w.Connect();
        var stream = await port.Ready;
        await WaitForRecording(w);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        var session = w.Current;
        Check(session != null && w.Group.Recording && w.Bus.Recording);
        Check(await w.Projects.LoadAsync(A));
        var before = w.Projects.Current;
        var bytes = Convert.FromHexString("2900BCE011010A03010081");
        stream.Deliver(Direction.RX, RawFormat.cEMI, bytes, 0, bytes.Length);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (w.Group.Appended != 1) await Task.Delay(2, stop.Token);
        var bus = w.Bus.Visible().Single();
        var group = w.Group.Visible().Single();
        Fixture.Project(path, "乙");
        Wrap(path, "Topology", "GroupAddresses");
        try { await w.Projects.LoadAsync(path); throw new Exception("错层工程没有拒绝"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("层次")); }
        Check(ReferenceEquals(before, w.Projects.Current) && w.Current == session &&
            w.Group.Recording && w.Bus.Recording && w.Bus.Visible().Single() == bus && w.Group.Visible().Single() == group);
        Check(await w.Projects.LoadAsync(B) && w.Projects.Current.Project!.Name == "乙" &&
            w.Current == session && w.Tx == 0 && port.Sends == 0 && w.Dropped == 0);
    }

    private static async Task ConflictHistory(string path)
    {
        Fixture.Project(path, "乙", "");
        Embed(path, "8");
        var w = Start();
        var s = w.Current!;
        Check(await w.Projects.LoadAsync(Product) && await w.Projects.LoadAsync(A) && w.Advance(s, 1));
        Check(await w.Projects.LoadAsync(path) && w.Advance(s, 1));
        var conflict = w.Group.Visible()[1];
        Check(conflict.Interpretation.Issue.Contains("版本冲突") && w.SetSampleDpt(conflict, "1.001") &&
            w.Group.Visible()[1].Interpretation.Value == "开" && w.Bus.Visible()[1].Interpretation == conflict.Interpretation);
        Check(await w.Projects.LoadAsync(A) && w.Advance(s, 1) && w.SetSampleDpt(conflict, null));
        Check(w.Group.Visible()[1] == conflict && w.Group.Visible()[2].Interpretation.Value == "关");
        foreach (string extension in new[] { ".csv", ".json" })
        {
            string output = FilePath("冲突" + extension);
            Check(await w.Group.Snapshot(false).SaveAsync(output) == 3);
            string text = File.ReadAllText(output);
            Check(text.Contains("1.001+5.001") && text.Contains("应用版本冲突") && text.Contains("HEX 00 41") &&
                text.Contains("工程内嵌 8 / 独立产品 7") && text.Contains("甲灯") && text.Contains("乙灯"));
            if (extension == ".json")
            {
                using var json = JsonDocument.Parse(text);
                Check(json.RootElement.GetProperty("记录")[1].GetProperty("DPT").GetString() == "冲突");
            }
        }
        string bus = FilePath("conflict.knxbus");
        Check(await w.Bus.BusSnapshot(false).SaveAsync(bus) == 3);
        for (int i = 0; i < 3; i++)
        {
            var history = await BusHistory.OpenAsync(bus);
            Check(history.Rows[1].Interpretation == conflict.Interpretation && File.ReadAllBytes(bus)[6] == 3);
            var replay = new ReplayWorkspace(history);
            replay.Record(MonitorKind.Group, true);
            replay.Record(MonitorKind.Bus, true);
            replay.Start();
            Check(replay.Advance(replay.Current!, TimeSpan.FromSeconds(1)));
            var row = replay.Group.Visible()[1];
            Check(replay.SetSampleDpt(row, "1.001") && replay.SetSampleDpt(row, null) &&
                replay.Group.Visible()[1].Interpretation == conflict.Interpretation);
            Check(await replay.Bus.BusSnapshot(false).SaveAsync(bus) == 3);
        }
    }

    private static async Task ProtectedExport(string path)
    {
        var w = Start();
        Check(await w.Projects.LoadAsync(A) && w.Advance(w.Current!, 1));
        string file = FilePath("target.knxbus");
        Check(await w.Bus.BusSnapshot(false).SaveAsync(file) == 1);
        var original = File.ReadAllBytes(file);
        foreach (string name in new[] { "密码=示例值", "Password : 示例值", "token = 示例值",
            "密钥：示例值", "口令=示例值", "Bearer example", "secret=示例值", "key=示例值" })
        {
            Fixture.Project(path, name);
            var test = Start();
            Check(await test.Projects.LoadAsync(path) && test.Advance(test.Current!, 1));
            try { await test.Bus.BusSnapshot(false).SaveAsync(file); throw new Exception("误保存"); }
            catch (InvalidDataException e) { Check(e.Message.Contains("工程名称") && !e.Message.Contains("示例值")); }
            Check(original.SequenceEqual(File.ReadAllBytes(file)));
            foreach (bool csv in new[] { true, false })
            {
                using var output = new MemoryStream();
                try { await test.Group.Snapshot(false).WriteAsync(output, csv); throw new Exception("错误导出"); }
                catch (InvalidDataException e) { Check(e.Message.Contains("敏感")); }
            }
        }
    }

    private static async Task Legacy(string path)
    {
        var w = Start();
        Check(w.Advance(w.Current!, 16));
        string file = FilePath("legacy.knxbus");
        Check(await w.Bus.BusSnapshot(false).SaveAsync(file) == 16);
        var bytes = File.ReadAllBytes(file);
        Check(bytes[6] == 2 && (await BusHistory.OpenAsync(file)).Rows[10].Capture.Input.Direction == Direction.TX);
        bytes[6] = 1;
        SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
        File.WriteAllBytes(file, bytes);
        Check((await BusHistory.OpenAsync(file)).Rows.All(r => r.PartialHistory));
        Fixture.Project(path, "密码键盘");
        var mixed = Start();
        Check(await mixed.Projects.LoadAsync(path) && mixed.Advance(mixed.Current!, 16));
        var snap = mixed.Bus.BusSnapshot(false) with { Incomplete = true };
        Check(await snap.SaveAsync(file) == 16 && File.ReadAllBytes(file)[6] == 3);
        var read = await BusHistory.OpenAsync(file);
        Check(read.Rows.All(r => r.PartialHistory) && read.Rows[10].Capture.Sequence == 11 &&
            read.Rows[10].Capture.Input.Direction == Direction.TX);
        var replay = new ReplayWorkspace(read);
        Check(replay.Current!.Capabilities.GroupWrite == Support.No && replay.Current.Capabilities.GroupRead == Support.No);
    }
}
