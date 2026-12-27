using System.IO.Compression;
using System.Xml.Linq;
using Knx.Diagnostics;

internal static partial class Program
{
    // 只用首轮已有的公共入口，允许在原版和修订版运行完全相同的对照。
    private static void EditXml(string file, string suffix, Action<XElement> edit)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        var item = zip.Entries.Single(e => e.FullName.EndsWith(suffix, StringComparison.Ordinal));
        using var stream = item.Open();
        var root = XElement.Load(stream);
        edit(root);
        stream.SetLength(0);
        stream.Position = 0;
        root.Save(stream);
    }

    private static void Wrap(string file, params string[] nodes)
    {
        EditXml(file, "/0.xml", root =>
        {
            var site = root.Descendants(root.Name.Namespace + "Installation").Single();
            var extra = new XElement(root.Name.Namespace + "Extra");
            foreach (string name in nodes)
            {
                var child = site.Element(root.Name.Namespace + name)!;
                child.Remove();
                extra.Add(child);
            }
            site.Add(extra);
        });
    }

    private static void Embed(string path, string version, bool hardware = false, string type = "DPST-5-1",
        string size = "1 Byte")
    {
        string product = FilePath("embedded.knxprod");
        Fixture.Product(product, type, size);
        using var src = ZipFile.OpenRead(product);
        using var dst = ZipFile.Open(path, ZipArchiveMode.Update);
        foreach (var entry in src.Entries)
        {
            if (!hardware && entry.Name == "Hardware.xml") continue;
            using var reader = new StreamReader(entry.Open());
            using var writer = new StreamWriter(dst.CreateEntry(entry.FullName).Open());
            writer.Write(reader.ReadToEnd().Replace("project/11", "project/20")
                .Replace("ApplicationVersion=\"7\"", $"ApplicationVersion=\"{version}\""));
        }
    }

    private static async Task InvalidShape(string mode)
    {
        string file = FilePath("shape.knxproj");
        Fixture.Project(file, "乙");
        if (mode == "重复信息")
            EditXml(file, "/project.xml", root =>
            {
                var info = root.Descendants(root.Name.Namespace + "ProjectInformation").Single();
                info.AddAfterSelf(new XElement(info.Name, new XAttribute("Name", "另一工程"),
                    new XAttribute("GroupAddressStyle", "Free")));
            });
        else Wrap(file, mode == "同时错层" ? ["Topology", "GroupAddresses"] : [mode]);
        var w = Start();
        Check(await w.Projects.LoadAsync(A) && w.Advance(w.Current!, 2));
        var old = w.Projects.Current;
        var session = w.Current;
        var bus = w.Bus.Visible().ToArray();
        var group = w.Group.Visible().ToArray();
        bool failed = false;
        try { await w.Projects.LoadAsync(file); }
        catch (InvalidDataException ex) { failed = ex.Message.Contains("层次") || ex.Message.Contains("唯一"); }
        Check(failed && ReferenceEquals(old, w.Projects.Current) && old.Index!.Revision == w.Projects.Current.Index!.Revision);
        Check(session == w.Current && w.Group.Recording && w.Bus.Recording && w.Tx == 0 &&
            w.Bus.Visible().SequenceEqual(bus) && w.Group.Visible().SequenceEqual(group));
        Check(await w.Projects.LoadAsync(B) && w.Projects.Current.Project!.Name == "乙");
    }

    private static async Task ConflictCase(bool reverse, string version)
    {
        var file = FilePath("mix.knxproj");
        Fixture.Project(file, "乙", "");
        Embed(file, version);
        var w = Start();
        Check(await w.Projects.LoadAsync(reverse ? file : Product));
        Check(await w.Projects.LoadAsync(reverse ? Product : file));
        var s = w.Projects.Current;
        Check(w.Advance(w.Current!, 2));
        var row = w.Group.Visible()[1].Interpretation;
        Check(!s.Objects.Single().Complete && s.Warnings.Any(x => x.Contains("冲突")) &&
            row.Dpt == "冲突" && row.Candidates == "1.001+5.001" && row.Value == "HEX 00 41" &&
            row.Issue.Contains("冲突") && row == w.Bus.Visible()[1].Interpretation);
    }

    private static async Task BusinessCase(string field)
    {
        var file = FilePath("labels.knxproj");
        Fixture.Project(file, "乙");
        string label = field == "Text" ? "口令面板" : "密码键盘";
        EditXml(file, field == "ProjectInformation" ? "/project.xml" : "/0.xml", root =>
        {
            var nodes = root.Descendants(root.Name.Namespace + (field == "Text" ? "ComObjectInstanceRef" : field));
            nodes.First().SetAttributeValue(field == "Text" ? "Text" : "Name", label);
        });
        var w = Start();
        Check(await w.Projects.LoadAsync(A) && w.Advance(w.Current!, 1));
        Check(await w.Projects.LoadAsync(file) && w.Advance(w.Current!, 2));
        w.Projects.Clear();
        Check(w.Advance(w.Current!, 1));
        string path = FilePath("labels.knxbus");
        var rows = w.Bus.Visible();
        Check(await w.Bus.BusSnapshot(false).SaveAsync(path) == 4);
        for (int i = 0; i < 3; i++)
        {
            var history = await BusHistory.OpenAsync(path);
            Check(history.Rows.Count == 4 && history.Rows[2].Interpretation.Project!.ToString().Contains(label));
            foreach (var (stored, original) in history.Rows.Zip(rows))
                Check(stored.Interpretation == original.Interpretation && stored.Capture.Sequence == original.Capture.Sequence
                    && stored.Capture.CapturedAt == original.Capture.CapturedAt && stored.Frame.RawHex == original.Frame.RawHex);
            Check(await new BusSnapshot(history.Taken, null, history.Rows).SaveAsync(path) == 4);
        }
    }

    private static async Task ReviewProbes()
    {
        int pass = 0, total = 0;
        async Task Run(string name, Func<Task> test)
        {
            total++;
            try { await test(); pass++; Console.WriteLine($"通过 {name}"); }
            catch (Exception e) { Console.WriteLine($"失败 {name} {e.Message}"); }
        }
        foreach (var mode in new[] { "Topology", "GroupAddresses", "同时错层", "重复信息" })
            await Run("F01 " + mode, () => InvalidShape(mode));
        await Run("F02 产品在前", () => ConflictCase(false, "8"));
        await Run("F02 工程在前", () => ConflictCase(true, "8"));
        await Run("F02 同版本异定义", () => ConflictCase(false, "7"));
        foreach (var name in new[] { "ProjectInformation", "DeviceInstance", "GroupAddress", "Text" })
            await Run("F03 " + name, () => BusinessCase(name));
        Console.WriteLine($"复现对照 {pass}/{total}");
        if (pass != total) Environment.ExitCode = 1;
    }
}
