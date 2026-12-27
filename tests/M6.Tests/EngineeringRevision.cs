using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static string RevisionFile(string name) => FilePath(name + ".knxwork");

    // 在修改后的原始 JSON 上重算摘要，确保拒绝发生在类型检查阶段。
    private static void KindFile(string path, int version, string kind)
    {
        string project = $$"""
            {"Id":"{{Guid.NewGuid()}}","Revision":1,"Name":"类型核对",{{(version == 2 ? "\"Notes\":\"\"," : "")}}
             "Nodes":[{"Id":"{{Guid.NewGuid()}}","Kind":{{kind}},"Name":"根节点",
             "Parent":"{{Guid.Empty}}","Number":0,"Location":"{{Guid.Empty}}","Model":"","Dpt":""}],"Links":[]}
            """;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project)));
        File.WriteAllText(path, $$"""{"Version":{{version}},"Digest":"{{hash}}","Project":{{project}}}""");
    }

    private static Node Insert(ProjectEditor editor, Kind kind, string name, Guid parent = default,
        int number = 0, Guid location = default)
    {
        var n = new Node(Guid.NewGuid(), kind, name, parent, number, location);
        editor.Apply(editor.Add(n), true);
        return editor.Current!.Get(n.Id);
    }

    // 同一组黑盒复现入口可在首轮与送审版分别运行。
    private static void EngineeringProbes()
    {
        int failures = 0;
        void Probe(string id, Action<ProjectEditor,string> test)
        {
            var e = new ProjectSession().Editor;
            e.Create("A");
            try
            {
                test(e, RevisionFile(id));
                Console.WriteLine(id + " 通过");
            }
            catch (InvalidOperationException ex)
            {
                failures++;
                Console.WriteLine(id + " 未通过 " + ex.Message);
            }
        }
        Probe("M8-F01", (e, file) =>
        {
            e.Save(file);
            e.Apply(e.Info("B", ""), true);
            e.Save();
            e.Save();
            Check(ProjectStore.Read(file + ".bak").Data.Name == "A");
        });
        Probe("M8-F02", (e, file) =>
        {
            var n = Insert(e, Kind.建筑, "原");
            e.Save(file);
            e.Save(RevisionFile("副本复现"));
            e.Apply(e.Edit(e.Current!.Get(n.Id) with { Name = "新" }), true);
            e.Save();
            MustReject(() => e.Apply(e.Edit(n with { Name = "旧" }), true));
            Check(e.Current.Get(n.Id).Name == "新");
        });
        Probe("M8-F03", (e, _) =>
        {
            var a = Insert(e, Kind.建筑, "东");
            var b = Insert(e, Kind.楼层, "一", a.Id);
            var r = Insert(e, Kind.房间, "办公室", b.Id);
            var s = Insert(e, Kind.房间, "办公室", b.Id);
            Check(e.Current!.Label(r) != e.Current.Label(s));
        });
        Probe("M8-F04", (e, _) => MustReject(() => e.Apply(e.Info("故障\uD800", ""), true)));
        Probe("M8-F05", (e, file) =>
        {
            KindFile(file, 2, "\"建筑, 区域\"");
            MustReject(() => e.Open(file, true));
        });
        Check(failures == 0);
    }

    private static void MustReject(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException) { return; }
        throw new InvalidOperationException("本应拒绝却执行成功。");
    }

    private static void EngineeringRevision()
    {
        EngineeringProbes();
        int count = 5;
        void Pass(string title) => Console.WriteLine($"M8 修订通过 {++count}  {title}");
        var session = new ProjectSession();
        var e = session.Editor;
        string path = RevisionFile("轮换"), backup = path + ".bak";
        CheckedProject Now() => e.Current!;
        void Apply(ProjectDraft d) => e.Apply(d, true);
        void Reject(Action action)
        {
            var before = Now();
            var index = session.Current;
            var dirty = e.Dirty;
            var filename = e.FileName;
            MustReject(action);
            Check(ReferenceEquals(before, Now()) && ReferenceEquals(index, session.Current)
                && dirty == e.Dirty && filename == e.FileName);
        }
        e.Create("A");
        e.Save(path);
        e.Save();
        Check(!File.Exists(backup));
        Apply(e.Info("B",""));
        e.Save();
        var previous = File.ReadAllBytes(backup);
        Apply(e.Info("临时",""));
        Apply(e.Undo());
        e.Save();
        Check(ProjectStore.Read(path).Data.Revision == Now().Data.Revision &&
            File.ReadAllBytes(backup).SequenceEqual(previous));
        Apply(e.Info("C",""));
        e.Save();
        e.Save();
        Check(ProjectStore.Read(backup).Data.Name == "B" && ProjectStore.Read(path).Data.Name == "C");
        Pass("F01 首次重复、撤销后保存、第二次修改与重复轮换");
        var current = File.ReadAllBytes(path);
        previous = File.ReadAllBytes(backup);
        File.WriteAllBytes(path, previous);
        Reject(() => e.Save());
        Check(File.ReadAllBytes(path).SequenceEqual(previous));
        File.WriteAllBytes(path, current);
        File.WriteAllText(backup, "占用");
        Reject(() => e.Save());
        Check(File.ReadAllText(backup) == "占用" && File.ReadAllBytes(path).SequenceEqual(current));
        File.WriteAllBytes(backup, previous);
        e.Open(backup, recover: true);
        Check(Now().Data.Name == "B" && e.FileName == null && e.Dirty);
        Pass("F01 干净状态仍检查外改、备份冲突与独立恢复");

        string legacy = RevisionFile("旧工程");
        KindFile(legacy, 1, "\"建筑\"");
        e.Open(legacy, true);
        var v1 = File.ReadAllBytes(legacy);
        File.WriteAllText(legacy + ".v1.bak", "迁移后外改");
        Reject(() => e.Save());
        Check(e.Dirty && File.ReadAllBytes(legacy).SequenceEqual(v1));
        File.WriteAllBytes(legacy + ".v1.bak", v1);
        e.Save();
        e.Save();
        Check(!e.Dirty && File.ReadAllBytes(legacy + ".bak").SequenceEqual(v1) &&
            File.ReadAllBytes(legacy + ".v1.bak").SequenceEqual(v1));
        Pass("F01 迁移前后备份校验及重复保存");

        string original = RevisionFile("原件"), copy = RevisionFile("新副本");
        e.Create("原件");
        var building = Insert(e, Kind.建筑, "园区");
        var floor = Insert(e, Kind.楼层, "四层", building.Id);
        var room1 = Insert(e, Kind.房间, "办公室", floor.Id);
        var room2 = Insert(e, Kind.房间, "办公室", floor.Id);
        var area = Insert(e, Kind.区域, "南", number: 1);
        var line = Insert(e, Kind.线路, "照明", area.Id, 2);
        var device = Insert(e, Kind.设备, "面板", line.Id, 3, room1.Id);
        Node Live() => Now().Get(device.Id);
        e.Save(original);
        var oldDraft = e.Edit(device with { Name = "原件改名" });
        e.Save(copy);
        Check(device == Live() && device.GetHashCode() == Live().GetHashCode());
        Reject(() => Apply(oldDraft));
        Reject(() => e.Edit(device with { Location = room2.Id }));
        Reject(() => e.Delete(device));
        Reject(() => e.Add(device with { Id = Guid.NewGuid(), Number = 8 }));
        var old = Live();
        Apply(e.Edit(old with { Name = "副本设备" }));
        e.Save();
        Reject(() => e.Edit(device with { Location = room2.Id }));
        Reject(() => e.Edit(old with { Location = room2.Id }));
        Reject(() => e.Edit(new Node(device.Id, Kind.设备, "伪造", line.Id, 7)));
        Check(Live().Name == "副本设备" && Live().Location == room1.Id && !e.Dirty);
        Pass("F02 同 ID 同内容副本、旧对象覆盖与重构对象拒绝");

        var sibling = Now().Get(room1.Id);
        Reject(() => e.Edit(sibling with { Id = room2.Id, Name = "串改" }));
        var copyNode = Live();
        Apply(e.Edit(copyNode with { Number = 12 }));
        Check(Now().Address(Live()) == 0x120C);
        Apply(e.Undo());
        Check(copyNode == Live());
        Reject(() => e.Edit(copyNode with { Number = 42 }));
        e.Save();
        var sameFile = Live();
        e.Open(copy);
        Reject(() => e.Edit(sameFile with { Number = 5 }));
        var other = new ProjectSession().Editor;
        other.Open(copy);
        Reject(() => e.Edit(other.Current!.Get(device.Id) with { Number = 6 }));
        Pass("F02 换 ID、撤销、重开与并行会话隔离");

        string Tag(Node n) => "[" + n.Id.ToString("N")[..8] + "]";
        string first = Tag(room1), second = Tag(room2);
        Check(Now().Label(room1).Contains(first) && Now().Label(room2).Contains(second));
        var move = e.Edit(Live() with { Location = room2.Id });
        Check(move.Description.Contains(first) && move.Description.Contains(second) &&
            move.Description.IndexOf(first, StringComparison.Ordinal) < move.Description.IndexOf(second, StringComparison.Ordinal));
        e.Apply(move, false);
        Check(Live().Location == room1.Id && !e.Dirty);
        Apply(e.Edit(Live() with { Location = room2.Id }));
        Check(Live().Location == room2.Id && Now().References(room2.Id).Contains(Tag(device)));
        Reject(() => e.Delete(Now().Get(room2.Id)));
        Apply(e.Undo());
        Check(Live().Location == room1.Id);
        Apply(e.Edit(Live() with { Location = room2.Id }));
        e.Save();
        e.Open(copy);
        Check(Live().Location == room2.Id && Now().Label(Live()).Contains(second));
        var fromCopy = Live();
        e.Open(original);
        Reject(() => e.Edit(fromCopy with { Number = 9 }));
        Check(Live().Name == "面板" && Live().Location == room1.Id);
        Pass("F02/F03 同名移房、拒绝、确认、引用、撤销、重开及切回原件");

        var c1 = new Node(Guid.Parse("11111111-0000-0000-0000-000000000001"), Kind.空间, "同名", room1.Id);
        var c2 = c1 with { Id = Guid.Parse("11111111-0000-0000-0000-000000000002") };
        Apply(e.Add(c1));
        Apply(e.Add(c2));
        Check(Now().Label(c1).Contains(c1.Id.ToString("N")) && Now().Label(c2).Contains(c2.Id.ToString("N")));
        var reparent = e.Edit(Now().Get(c1.Id) with { Parent = room2.Id });
        Check(reparent.Description.Contains(first) && reparent.Description.Contains(second));
        Pass("F03 同名上级及短标识碰撞回退");

        string unicode = RevisionFile("字符");
        e.Save(unicode);
        string valid = new string('中', 510) + "🏠";
        Apply(e.Info(valid, "智能🌐建筑𠀀"));
        Apply(e.Edit(Live() with { Model = valid, Name = "开关💡" }));
        e.Save();
        e.Open(unicode);
        Check(!e.Dirty && Now().Data.Name == valid && Now().Data.Notes == "智能🌐建筑𠀀" &&
            Live().Name == "开关💡" && Live().Model == valid);
        Pass("F04 合法代理对、中文扩展字与 512 码元往返");
        var good = File.ReadAllBytes(unicode);
        var bak = File.ReadAllBytes(unicode + ".bak");
        Apply(e.Info("未保存", "保留"));
        foreach (string invalid in new[] { "\uD800", "\uDC00", "甲\uD801乙", "中\uDC00文", "a" + valid })
        {
            Reject(() => e.Info(invalid, ""));
            Reject(() => e.Info("名称", invalid));
            Reject(() => e.Edit(Live() with { Model = invalid }));
            Reject(() => e.Edit(Live() with { Name = invalid }));
            Reject(() => ProjectStore.Save(unicode, Now().Data with { Notes = invalid }, ProjectStore.Read(unicode).Stamp));
        }
        Check(e.Dirty && Now().Data.Name == "未保存" && good.SequenceEqual(File.ReadAllBytes(unicode))
            && bak.SequenceEqual(File.ReadAllBytes(unicode + ".bak")));
        Pass("F04 高低孤立代理、混合文本、513 码元与存储入口保护");

        foreach (int version in new[] { 1, 2 })
        {
            string malformed = RevisionFile("枚举" + version);
            foreach (var kind in new[] { "\"建筑, 区域\"", "\"建筑,建筑\"", "\"未知\"", "\"4\"", "4",
                "-1", "44", "4.0", "null", "true", "\"\"", "\" 区域\"", "\"区域　\"", "\"区域\\t\"", "\"区域\\u0000\"" })
            {
                KindFile(malformed, version, kind);
                var invalid = File.ReadAllBytes(malformed);
                using var doc = JsonDocument.Parse(invalid);
                var root = doc.RootElement;
                Check(root.GetProperty("Digest").GetString() ==
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.GetProperty("Project").GetRawText()))));
                Reject(() => e.Open(malformed, true));
                Check(invalid.SequenceEqual(File.ReadAllBytes(malformed)) && !File.Exists(malformed + ".v1.bak") &&
                    good.SequenceEqual(File.ReadAllBytes(unicode)) && bak.SequenceEqual(File.ReadAllBytes(unicode + ".bak")));
            }
            KindFile(malformed, version, "\"区域\"");
            var parsed = ProjectStore.Read(malformed);
            Check(parsed.Data.Nodes.Single().Kind == Kind.区域 && parsed.Migrated == (version == 1));
            Pass($"F05 v{version} 有效摘要 15 项异常拒绝及正式名称对照");
        }
        Console.WriteLine($"M8 第二轮专项 {count}/{count}");
    }
}
