using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Projects;

internal static partial class Program
{
    private static async Task WaitForRecording(OnlineWorkspace w)
    {
        // 模拟适配器 RunAsync 到达后，工作区仍需发布在线会话。
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!w.CanRecord(MonitorKind.Group) || !w.CanRecord(MonitorKind.Bus))
            await Task.Delay(2, deadline.Token);
    }

    private static async Task EngineeringCases()
    {
        int count = 0;
        void Pass(string name) => Console.WriteLine($"M8 通过 {++count}  {name}");
        var port = new Port();
        await using var w = new OnlineWorkspace(port, new(Transport.Usb, "usb"));
        w.Connect();
        var stream = await port.Ready;
        await WaitForRecording(w);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        var session = w.Projects;
        var editor = session.Editor;
        string path = FilePath("测试.knxwork"), copy = FilePath("副本.knxwork"), bad = FilePath("坏.knxwork");
        var input = Convert.FromHexString("2900BCE011010A03010081");
        void Receive() => stream.Deliver(Direction.RX, RawFormat.cEMI, input, 0, input.Length);
        void Apply(ProjectDraft d) => editor.Apply(d, true);
        Engineering Data() => editor.Current!.Data;
        void Reject(Action action)
        {
            var before = editor.Current;
            var snapshot = session.Current;
            var file = editor.FileName;
            var dirty = editor.Dirty;
            try { action(); }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Check(ReferenceEquals(editor.Current, before) && ReferenceEquals(session.Current, snapshot)
                    && editor.FileName == file && dirty == editor.Dirty);
                return;
            }
            throw new Exception("预期拒绝但操作成功。");
        }
        Node Add(Kind kind, string name, Node? parent = null, int number = 0, Guid location = default,
            string model = "", string dpt = "")
        {
            var n = new Node(Guid.NewGuid(), kind, name, parent?.Id ?? default, number, location, model, dpt);
            Apply(editor.Add(n));
            return editor.Current!.Get(n.Id);
        }

        string ets = FilePath("m8.knxproj"), product = FilePath("m8.knxprod");
        Fixture.Project(ets, "来源");
        Fixture.Product(product);
        Check(await session.LoadAsync(ets) && await session.LoadAsync(product));
        var original = session.Current;
        Receive();
        editor.Create("项目");
        Check(session.Current.Project == null && editor.Dirty && session.Current.Index!.Target(2563) == "—");
        Reject(() => editor.Close());
        Reject(() => session.Clear());
        Reject(() => session.LoadAsync(ets));
        Pass("新建、未保存关闭保护与只读隔离");
        var rejected = editor.Info("新名", "备注");
        var before = Data();
        editor.Apply(rejected, false);
        Check(ReferenceEquals(before, Data()) && rejected.Description.Contains("新名"));
        Apply(editor.Info("工程甲", "样板"));
        Reject(() => Apply(rejected));
        Pass("未确认零变更、旧草稿拒绝");
        var a = Add(Kind.建筑, "A");
        var b = Add(Kind.建筑, "B");
        var f = Add(Kind.楼层, "一楼", a);
        var r = Add(Kind.房间, "客厅", f);
        var space = Add(Kind.空间, "北区", r);
        var r2 = Add(Kind.房间, "餐厅", f);
        Apply(editor.Edit(f with { Parent = b.Id, Name = "首层" }));
        Apply(editor.Edit(space with { Parent = r2.Id }));
        Apply(editor.Delete(editor.Current!.Get(a.Id)));
        Check(editor.Current!.PathOf(space with { Parent = r2.Id }) == "B › 首层 › 餐厅 › 北区");
        Reject(() => editor.Delete(editor.Current!.Get(f.Id)));
        Reject(() => editor.Edit(editor.Current!.Get(f.Id) with { Parent = r.Id }));
        Pass("建筑与空间移动、重命名、删除及成环保护");

        var area = Add(Kind.区域, "主区", number: 1);
        var line = Add(Kind.线路, "照明线", area, 1);
        var other = Add(Kind.线路, "备用", area, 2);
        var device = Add(Kind.设备, "墙面", line, 1, r.Id, "M-0001_P");
        Reject(() => Add(Kind.设备, "重复", line, 1));
        Reject(() => Add(Kind.区域, "越界", number: 16));
        Reject(() => Add(Kind.设备, "越界", line, 256));
        Reject(() => Add(Kind.设备, "保留", line, 0));
        Reject(() => editor.Edit(device with { Parent = r.Id }));
        Reject(() => editor.Delete(editor.Current!.Get(r.Id)));
        Pass("物理地址边界、冲突、拓扑和空间引用");
        var main = Add(Kind.主组, "开关", number: 1);
        var middle = Add(Kind.中组, "楼层", main, 2);
        var g = Add(Kind.组地址, "灯甲", middle, 3, dpt: "1.001");
        Reject(() => Add(Kind.组地址, "重复", middle, 3));
        Reject(() => editor.Edit(g with { Dpt = "1.1" }));
        Reject(() => editor.Edit(middle with { Number = 8 }));
        Reject(() => editor.Match(editor.Current!.Get(device.Id)));
        var g2 = Add(Kind.组地址, "灯乙", middle, 4, dpt: "1.001");
        Check(session.Current.Index!.Target(2563) == "灯甲");
        Pass("组址三级编号、DPT 与来源缺项保护");
        Apply(editor.Match(editor.Current!.Get(device.Id)));
        Check(Data().Links.Length == 2 && Data().Links.All(l => l.Device == device.Id && l.Version == "7"));
        Check(session.Current.Index!.Detail(2563)!.Objects.Contains("O-1_R-1"));
        Receive();
        Pass("M6 设备与两项静态关联映射");
        Reject(() => editor.Delete(editor.Current!.Get(g.Id)));
        Reject(() => editor.Delete(editor.Current!.Get(device.Id)));
        Reject(() => editor.Edit(g with { Dpt = "5.001" }));
        Reject(() => editor.Edit(device with { Model = "新型号" }));
        Pass("已关联删除、类型冲突和不兼容替换阻断");
        var moved = device with { Parent = other.Id, Number = 33, Location = space.Id };
        Apply(editor.Edit(moved));
        Apply(editor.Edit(area with { Number = 3 }));
        Check(session.Current.Index!.Source(0x3221) == "墙面" && session.Current.Index.Source(0x1101) == "—");
        Check(Data().Links[0].Device == moved.Id && editor.Current.Get(device.Id).Location == space.Id);
        Pass("换线、移房与区域改址保留身份");
        var m2 = Add(Kind.中组, "二层", main, 3);
        Apply(editor.Edit(g with { Parent = m2.Id, Name = "新灯", Number = 17 }));
        Check(session.Current.Index!.Target(2563) == "—" && session.Current.Index.Target(2833) == "新灯"
            && Data().Links.Any(l => l.Group == g.Id));
        Apply(editor.Undo());
        Check(session.Current.Index!.Target(2563) == "灯甲");
        Pass("组址移动、改名、修改与撤销恢复引用");
        Apply(editor.Detach(editor.Current!.Get(moved.Id)));
        Apply(editor.Edit(editor.Current!.Get(moved.Id) with { Model = "新版" }));
        Check(Data().Links.IsEmpty && editor.Current.Get(device.Id).Location == space.Id);
        Apply(editor.Delete(editor.Current!.Get(g2.Id)));
        Apply(editor.Undo());
        Apply(editor.Undo());
        Apply(editor.Undo());
        Check(Data().Links.Length == 2 && editor.Current.Get(device.Id).Model == moved.Model);
        Pass("显式解除、替换、删除及多步撤销");
        editor.Save(path);
        var saved = Data();
        editor.Close();
        Check(ReferenceEquals(original, session.Current));
        editor.Open(path);
        Check(!editor.Dirty && Data().Id == saved.Id && Data().Notes == "样板" && Data().Revision == saved.Revision
            && Data().Nodes.SequenceEqual(saved.Nodes) && Data().Links.SequenceEqual(saved.Links));
        Pass("关闭恢复只读上下文、工程重开逐项一致");
        editor.Save(copy);
        var newId = Data().Id;
        Check(newId != saved.Id && Data().Nodes.SequenceEqual(saved.Nodes));
        Apply(editor.Edit(editor.Current!.Get(g.Id) with { Name = "副本灯" }));
        Receive();
        editor.Save();
        Reject(() => editor.Save(path));
        editor.Open(path);
        Check(Data().Id == saved.Id && session.Current.Index!.Target(2563) == "灯甲");
        Pass("另存副本与同址名称隔离，拒绝覆盖");
        editor.Open(copy + ".bak", recover: true);
        Check(editor.FileName == null && editor.Dirty && Data().Id != newId && Data().Nodes.SequenceEqual(saved.Nodes));
        Pass("备份恢复为独立副本");
        editor.Open(path, true);
        byte[] bytes = File.ReadAllBytes(path);
        Apply(editor.Info("修改", ""));
        Directory.CreateDirectory(path + ".bak");
        Reject(() => editor.Save());
        Directory.Delete(path + ".bak");
        Check(File.ReadAllBytes(path).SequenceEqual(bytes) && editor.Dirty);
        Check(!Dir.EnumerateFiles("*.tmp").Any());
        Pass("临时文件回读后替换失败，原件逐字节不变");
        File.Copy(copy, path + ".bak");
        Reject(() => editor.Save());
        Check(File.ReadAllBytes(path + ".bak").SequenceEqual(File.ReadAllBytes(copy)));
        File.Delete(path + ".bak");
        File.WriteAllText(path + ".bak", "其他文件");
        Reject(() => editor.Save());
        Check(File.ReadAllText(path + ".bak") == "其他文件" && File.ReadAllBytes(path).SequenceEqual(bytes));
        File.Delete(path + ".bak");
        Pass("同名异工程备份与非工程文件不覆盖");
        File.WriteAllBytes(path + ".残留.tmp", [1,2]);
        File.WriteAllBytes(path, File.ReadAllBytes(copy));
        Reject(() => editor.Save());
        Check(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(copy)));
        File.WriteAllBytes(path, bytes);
        editor.Save();
        Check(ProjectStore.Read(path).Data.Name == "修改" && File.ReadAllBytes(path + ".bak").SequenceEqual(bytes));
        Pass("残留临时文件隔离、外部改写保护、重新保存");
        foreach (string broken in new[] { "", "{", "null", "{\"Version\":2,\"Version\":1}",
            Encoding.UTF8.GetString(bytes).Replace("\"Version\":2", "\"Version\":8"),
            Encoding.UTF8.GetString(bytes).Replace("\"Revision\":", "\"Revision\":9") })
        {
            File.WriteAllText(bad, broken);
            Reject(() => editor.Open(bad));
        }
        Pass("截断、重复键、校验失配和未知版本保留会话");
        void WriteVersion(int version, object value)
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(value,
                new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter<Kind>() } });
            var digest = Convert.ToHexString(SHA256.HashData(payload));
            File.WriteAllText(bad, $$"""{"Version":{{version}},"Digest":"{{digest}}","Project":{{Encoding.UTF8.GetString(payload)}}}""");
        }
        WriteVersion(2, new { saved.Id, saved.Revision, saved.Name, saved.Notes,
            Nodes = new[] { new { b.Id, b.Kind, b.Name, b.Location, b.Model, b.Dpt, b.Number } },
            Links = Array.Empty<SourceLink>() });
        Reject(() => editor.Open(bad));
        WriteVersion(2, saved with { Nodes = saved.Nodes.Add(g) });
        Reject(() => editor.Open(bad));
        WriteVersion(2, saved with { Links = [saved.Links[0] with { Group = Guid.NewGuid() }] });
        Reject(() => editor.Open(bad));
        Pass("有效摘要内的缺字段、重复身份与悬空引用拒绝");
        WriteVersion(1, new { saved.Id, saved.Revision, saved.Name, Nodes = saved.Nodes.Remove(moved), saved.Links });
        Reject(() => editor.Open(bad));
        WriteVersion(1, new { saved.Id, saved.Revision, saved.Name, saved.Nodes, saved.Links });
        var old = File.ReadAllBytes(bad);
        File.WriteAllText(bad + ".v1.bak", "占用");
        Reject(() => editor.Open(bad));
        File.Delete(bad + ".v1.bak");
        editor.Open(bad);
        Check(editor.Dirty && Data().Notes == "" && Data().Links.SequenceEqual(saved.Links)
            && File.ReadAllBytes(bad + ".v1.bak").SequenceEqual(old) && File.ReadAllBytes(bad).SequenceEqual(old));
        editor.Save();
        editor.Open(bad);
        Check(!editor.Dirty && Data().Id == saved.Id);
        Apply(editor.Info("迁移后", "第二次保存"));
        editor.Save();
        var migratedBackup = File.ReadAllBytes(bad + ".bak");
        editor.Save();
        Check(ProjectStore.Read(bad).Data.Name == "迁移后" && ProjectStore.Read(bad + ".bak").Data.Name == saved.Name &&
            File.ReadAllBytes(bad + ".bak").SequenceEqual(migratedBackup) &&
            File.ReadAllBytes(bad + ".v1.bak").SequenceEqual(old));
        Pass("合成 v1 迁移、备份冲突、迁移失败及 v2 重开");
        editor.Close();
        Receive();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (w.Group.Appended < 4 || w.Bus.Appended < 4) await Task.Delay(2, stop.Token);
        foreach (var page in new[] { w.Group, w.Bus })
            Check(page.Visible().Select(r => r.Interpretation.TargetName).SequenceEqual(["来源灯","灯甲","副本灯","来源灯"]));
        Pass("双监视器历史冻结与来源恢复");
        Check(port.Sends == 0 && w.Tx == 0 && w.Rx == 4 && w.Parsed == 4 && w.Dropped == 0);
        Pass("模拟在线编辑零发送、零丢弃");
        Console.WriteLine($"M8 工程专项 {count}/{count}");
    }
}
