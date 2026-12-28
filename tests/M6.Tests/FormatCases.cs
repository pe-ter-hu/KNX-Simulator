using System.Text.Json;
using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    // 同一套外部入口可单独放回首轮业务代码执行。每例重建 A 和产品库，例内始终复用同一编辑器。
    private static void FormatCases()
    {
        string[] names = [
            "改名保存，失败后原会话继续另存", "改名直接另存", "备注", "新增设备", "编辑及撤销",
            "连续导入", "直接打开 v2", "新建", "关闭再开 v2", "恢复 v2", "v2/v3 连续切换",
            "导入取消、写入失败和过期预览", "清空 v3", "导入后首次配置升级", "取消升级",
            "未编辑直接另存", "v3 另存与固定引用隔离", "原包、来源与退役资格", "删除设备",
            "建筑调整", "物理地址", "v3 撤销及备份恢复", "升级前生成的撤销预览"
        ];
        int passed = 0;
        for (int i = 1; i <= names.Length; i++)
        {
            string label = $"M11-F01-{i:00} {names[i-1]}";
            try
            {
                FormatCase(i);
                Console.WriteLine("通过  " + label);
                passed++;
            }
            catch (Exception ex) { Console.Error.WriteLine($"失败  {label} · {ex.Message}"); }
        }
        Console.WriteLine($"M11-F01 通过 {passed}/{names.Length}");
        if (passed != names.Length) Environment.ExitCode = 1;
    }

    private static (int Version, bool Present, int Count) FormatOnDisk(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        bool found = root.GetProperty("Project").TryGetProperty("Configurations", out var c);
        return (root.GetProperty("Version").GetInt32(), found, found ? c.GetProperty("Items").GetArrayLength() : 0);
    }

    private static void FormatCase(int number)
    {
        string PathFor(string name) => FilePath($"格式{number}-{name}");
        string a = PathFor("A.knxwork"), b = PathFor("B.knxwork"), copy = PathFor("副本.knxwork");
        string source = PathFor("来源.knxproj"), package = PathFor("产品.knxprod"), folder = PathFor("库");
        Fixture.ImportFile(source);
        Fixture.Zip(package, ("M-1/Hardware.xml", Fixture.ParameterXml()));
        var e = Manual(a);
        CheckedProject P() => e.Current!;
        Engineering Data() => P().Data;
        void Apply(ProjectDraft draft) => e.Apply(draft, true);
        void Rename() => Apply(e.Info("改名 🌱", Data().Notes));
        static void Reject(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException) { return; }
            throw new Exception("操作应拒绝");
        }
        static Action Protect(params string[] files)
        {
            var bytes = files.ToDictionary(f => f, f => File.Exists(f) ? File.ReadAllBytes(f) : null);
            return () =>
            {
                foreach (var (path, original) in bytes)
                    Check(original == null ? !File.Exists(path) : File.ReadAllBytes(path).SequenceEqual(original), path);
            };
        }
        void Verify(string path, int version = 2, int count = 0)
        {
            var disk = FormatOnDisk(path);
            Check(disk == (version, version == 3, count), $"落盘 (版本, 配置字段, 数量) = {disk}");
            var expected = Data();
            Check(!e.Dirty && !e.NeedsUpgrade && expected.Devices.Length == count);
            e.Open(path);
            Check(Data().Id == expected.Id && Data().Revision == expected.Revision && Data().SameContent(expected));
            Check(e.OriginWarning == "" && ManualDeviceEvidence.Inspect(Data()).Earlier != null);
        }

        var device = Data().Nodes.Single(n => n.Kind == Kind.设备);
        var retired = Insert(e, Kind.设备, "退役", device.Parent, 2);
        Apply(e.Delete(retired));
        var middle = Insert(e, Kind.中组, "中", Insert(e, Kind.主组, "主").Id);
        var group = Insert(e, Kind.组地址, "灯", middle.Id, 1);
        Apply(e.Edit(group with { Dpt = "1.001" }));
        e.Save();
        var db = ProductLibrary.Open(folder);
        db = db.Commit(db.PreviewImport(package), true);
        void Bind(Guid id) => db = db.Commit(db.PreviewBind(P(), id, db.Entries.Single()), true, P());
        DeviceDraft Open(Guid id) => DeviceDraft.Open(P(), P().Get(id), db, package);
        Bind(device.Id);
        Apply(e.Configure(Open(device.Id).Set("S","42").Flag("APP_O-1","WriteFlag",false)
            .Associate("APP_O-1", P().Get(group.Id), true)));
        Check(e.NeedsUpgrade);
        var earlyUndo = e.Undo();
        e.Save(confirmUpgrade:true);
        var first = P();
        var pin = db.Binding(first, device.Id);
        Check(pin != null && FormatOnDisk(a) == (3,true,1));
        string origin = ManualDeviceEvidence.FileName(Data().Id);
        var unchanged = Protect(a, a+".bak", origin, origin+".bak", origin+".retired", package,
            Path.Combine(a+".v2-archive","original.knxwork"));
        void Original()
        {
            unchanged();
            Check(ProductLibrary.Open(folder).Binding(first, device.Id) == pin);
            Check(ManualDeviceEvidence.Inspect(first.Data).Earlier!.SequenceEqual([retired.Id]));
        }

        if (number == 12)
        {
            var draft = e.PreviewImport(source);
            e.ApplyImport(draft,b,false);
            Check(P() == first && !File.Exists(b));
            File.WriteAllText(b+".lock","占用");
            Reject(() => e.ApplyImport(draft,b,true));
            File.Delete(b+".lock");
            Check(P() == first && !File.Exists(b+".import.txt"));
            e.Open(a);
            Reject(() => e.ApplyImport(draft,b,true));
            var changed = e.PreviewImport(source);
            File.AppendAllText(source,"x");
            Reject(() => e.ApplyImport(changed,b,true));
            Check(!File.Exists(b) && !e.NeedsUpgrade);
            Original();
            Verify(a,3,1);
            return;
        }
        if (number is 13 or 22 or 23)
        {
            if (number == 23)
            {
                try { Apply(earlyUndo); }
                catch (InvalidOperationException ex) when (ex.Message.Contains("过期")) { }
                if (e.Dirty)
                {
                    e.Save(copy);
                    throw new Exception($"升级前撤销预览未过期，另存={FormatOnDisk(copy)}");
                }
                Check(!e.Dirty && P() == first);
            }
            Apply(number == 13 ? e.ClearConfiguration(Open(device.Id)) : e.Undo());
            e.Save();
            Verify(a,3,0);
            Check(FormatOnDisk(a+".bak") == (3,true,1));
            if (number == 22)
            {
                e.Open(a+".bak", recover:true);
                e.Save(copy);
                Verify(copy,3,1);
                Check(Data().Id != first.Data.Id && db.Binding(P(),device.Id) == null);
            }
            return;
        }
        if (number == 17)
        {
            e.Save(copy);
            Verify(copy,3,1);
            Check(Data().Id != first.Data.Id && db.Binding(P(),device.Id) == null);
            Reject(() => Open(device.Id));
            Original();
            return;
        }
        if (number is >= 7 and <= 11)
        {
            var other = Manual(b);
            if (number == 9) e.Close();
            if (number == 8) e.Create("新工程");
            else if (number == 10)
            {
                other.Apply(other.Info("新版",""),true);
                other.Save();
                e.Open(b+".bak", recover:true);
                Check(Data().Id != other.Current!.Data.Id && Data().Name == "手建工程");
            }
            else e.Open(b);
            Rename();
            string? target = e.FileName == null ? copy : null;
            e.Save(target);
            Verify(target ?? b);
            if (number == 11)
            {
                foreach (var path in new[]{a,b,a})
                {
                    e.Open(path);
                    Verify(path,path == a ? 3 : 2,path == a ? 1 : 0);
                }
            }
            Original();
            return;
        }

        e.ApplyImport(e.PreviewImport(source),b,true);
        var imported = Data();
        Check(imported.Id != first.Data.Id && imported.Configurations == null && imported.Links.Length == 3);
        Check(FormatOnDisk(b) == (2,false,0) && !e.NeedsUpgrade);
        string receipt = ManualDeviceEvidence.FileName(imported.Id);
        var original = File.ReadAllBytes(b);
        var proof = File.ReadAllBytes(receipt);
        var protectB = Protect(b,b+".bak",receipt,receipt+".bak",receipt+".retired");
        var report = Protect(b+".import.txt");
        Check(ManualDeviceEvidence.Inspect(imported).Active.Length == 0);
        Node Add() => Insert(e,Kind.设备,"手建",Data().Nodes.Single(n=>n.Kind==Kind.线路).Id,90);
        void CheckBackup()
        {
            Check(File.ReadAllBytes(b+".bak").SequenceEqual(original));
            Check(File.ReadAllBytes(receipt+".bak").SequenceEqual(proof));
        }
        void SaveEdit()
        {
            e.Save();
            Verify(b);
            CheckBackup();
        }
        switch (number)
        {
            case 1:
                Rename();
                Console.WriteLine($"F01-A 配置字段={Data().Configurations!=null} NeedsUpgrade={e.NeedsUpgrade}");
                try { e.Save(); }
                catch (InvalidOperationException ex) when (ex.Message.Contains("升级预览"))
                {
                    protectB();
                    e.Save(copy);
                    Console.WriteLine($"F01-A {ex.Message} 原件={FormatOnDisk(b)} 同会话另存={FormatOnDisk(copy)}");
                    throw;
                }
                CheckBackup();
                Console.WriteLine($"F01-A 保存={FormatOnDisk(b)}");
                Check(FormatOnDisk(b) == (2,false,0));
                e.Save(copy);
                Console.WriteLine($"F01-B 同会话另存={FormatOnDisk(copy)}");
                Verify(copy);
                Check(Data().Id != imported.Id && Data().Name == "改名 🌱");
                e.Open(b);
                Verify(b);
                Check(Data().Name == "改名 🌱");
                break;
            case 2: case 16:
                if (number == 2) Rename();
                e.Save(copy);
                Console.WriteLine($"F01-{number:00} 另存={FormatOnDisk(copy)}");
                protectB();
                Verify(copy);
                Check(Data().Id != imported.Id && Data().Name == (number == 2 ? "改名 🌱" : imported.Name));
                break;
            case 3:
                Apply(e.Info(imported.Name,"备注"));
                SaveEdit();
                Check(Data().Notes == "备注");
                break;
            case 4:
                var added = Add();
                SaveEdit();
                Check(ManualDeviceEvidence.Inspect(Data()).Active.SequenceEqual([added.Id]));
                break;
            case 5:
                Rename();
                Apply(e.Undo());
                e.Save();
                Verify(b);
                Check(Data().SameContent(imported) && !File.Exists(b+".bak") && !File.Exists(receipt+".bak"));
                break;
            case 6:
                Fixture.ImportFile(source,x=>x.Replace("客厅🌱","另一工程"));
                e.ApplyImport(e.PreviewImport(source),copy,true);
                Check(Data().Id != imported.Id && Data().Name == "另一工程");
                Rename();
                e.Save();
                Verify(copy);
                protectB();
                report();
                Original();
                return;
            case 14: case 15:
                var unit = Add();
                SaveEdit();
                Bind(unit.Id);
                var v2 = File.ReadAllBytes(b);
                var before = Protect(b,b+".bak",receipt,receipt+".bak",receipt+".retired");
                var registered = db.Binding(P(),unit.Id);
                Apply(e.Configure(Open(unit.Id).Set("S","42")));
                Check(e.NeedsUpgrade && e.UpgradePreview.Contains("v2 → v3"));
                Reject(() => e.Save());
                Reject(() => e.Save(copy));
                before();
                Check(!File.Exists(copy) && !Directory.Exists(b+".v2-archive"));
                if (number == 14)
                {
                    e.Save(confirmUpgrade:true);
                    Verify(b,3,1);
                    Check(File.ReadAllBytes(Path.Combine(b+".v2-archive","original.knxwork")).SequenceEqual(v2));
                    Check(Data().Devices.Single().Parameters.Single().Raw == "42");
                }
                else
                {
                    e.Open(b,discard:true);
                    Verify(b);
                    before();
                }
                Check(registered != null && ProductLibrary.Open(folder).Binding(P(),unit.Id) == registered);
                break;
            case 18:
                Check(imported.Links.All(l=>db.Binding(P(),l.Device)==null));
                e.Open(a);
                Reject(() => e.Add(new Node(retired.Id,Kind.设备,"复用",device.Parent,2)));
                var preview = e.Configure(Open(device.Id).Set("S","43"));
                File.Move(package,package+".off");
                try { Reject(() => Apply(preview)); }
                finally { File.Move(package+".off",package); }
                Check(!e.Dirty);
                Verify(a,3,1);
                e.Open(b);
                Verify(b);
                protectB();
                break;
            case 19:
                var removed = Add();
                Apply(e.Delete(removed));
                e.Save();
                Verify(b);
                Check(ManualDeviceEvidence.Inspect(Data()).Earlier!.SequenceEqual([removed.Id]));
                break;
            case 20:
                var floor = Data().Nodes.Single(n=>n.Kind==Kind.楼层);
                Apply(e.Edit(floor with {Name="二层"}));
                SaveEdit();
                Check(P().Get(floor.Id).Name == "二层");
                break;
            case 21:
                var changed = Data().Nodes.First(n=>n.Kind==Kind.设备);
                Apply(e.Edit(changed with {Number=88}));
                SaveEdit();
                Check(P().Get(changed.Id).Number == 88);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(number));
        }
        Check(Data().Links.SequenceEqual(imported.Links));
        report();
        Original();
    }
}
