using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static string Alias(string xml, string target = "D2", string fields = "") => xml
        .Replace("</ComObjectTable>", """<ComObject Id="D2" ObjectSize="1 Bit" DatapointType="DPST-1-1"/></ComObjectTable>""")
        .Replace("</ComObjectRefs>", $"""<ComObjectRef Id="O-1" RefId="{target}" {fields}/></ComObjectRefs>""");

    private static string Foreign(string xml, string scope) => xml.Replace("P-1-0_GA-", scope+"_GA-")
        .Replace("Links=\"GA-", $"Links=\"{scope}_GA-").Replace(" GA-2\"", $" {scope}_GA-2\"");

    private static string SecondFlag(string xml, string flags) =>
        xml.Replace("Address=\"2\" ProductRefId", $"Address=\"2\" {flags} ProductRefId");

    private static (Engineering Data, string Report) RoundTrip(Func<string,string> change)
    {
        string path = FilePath("复审.knxproj"), target = FilePath(Guid.NewGuid()+".knxwork");
        Fixture.ImportFile(path,change);
        var editor = new ProjectSession().Editor;
        var draft = editor.PreviewImport(path);
        editor.ApplyImport(draft,target,true);
        editor.Close();
        editor.Open(target);
        var data = editor.Current!.Data;
        string report = File.ReadAllText(target+".import.txt");
        Check(data.Nodes.SequenceEqual(draft.Source.Candidate.Nodes) && data.Links.SequenceEqual(draft.Source.Candidate.Links)
            && report == draft.Description);
        return (data,report);
    }

    // 同一测试文件可直接编入首轮宿主。独立执行所有复现，不因首个失败漏测后续缺陷。
    private static void ImportProbes()
    {
        int passed = 0;
        void Run(string id, Func<string,string> change, Func<Engineering,string,bool> expected)
        {
            try
            {
                var (data,report) = RoundTrip(change);
                Console.WriteLine($"{id} 重开节点 {data.Nodes.Length} 关联 {data.Links.Length} 版本 {data.Links.FirstOrDefault()?.Version} " +
                    $"定义 {data.Links.FirstOrDefault()?.Definition} 位置损失 {report.Contains("未转换 · 设备位置")}");
                if (!expected(data,report)) return;
            }
            catch (InvalidDataException e) when (id == "F01" && e.Message.Contains("作用域"))
            {
                Console.WriteLine($"F01 明确拒绝 {e.Message}");
            }
            passed++;
        }
        Run("F01",s => Foreign(s,"P-1-1"), (d,r) => d.Links.Length == 0 && r.Contains("作用域"));
        Run("F02",s => s.Replace("ApplicationVersion=\"9\"","ApplicationVersion=\"oops\""),
            (d,r) => d.Nodes.Length == 13 && d.Links.Length == 0 && r.Contains("版本非法"));
        Run("F03",s => Alias(s),(d,r) => d.Links.Length == 0 && r.Contains("引用歧义") &&
            r.Contains("APP_O-1 → D") && r.Contains("O-1 → D2"));
        Run("F04",s => SecondFlag(s,"IsInterface=\"TRUE\""),(d,r) =>
            d.Nodes.Length == 12 && d.Links.Length == 2 && r.Contains("IsInterface=“TRUE”"));
        Run("F05",s => SecondFlag(s,"IsInterface=\"true\""),(d,r) =>
            d.Nodes.Length == 12 && d.Links.Length == 2 && r.Contains("未转换 · 设备位置 P-1-0_DI-2 → S 窗边") && r.Contains("位置 1/2"));
        Console.WriteLine($"M9 首轮缺陷对照 {passed}/5");
        if (passed != 5) Environment.ExitCode = 1;
    }

    private static async Task ImportRevision()
    {
        ImportProbes();
        Check(Environment.ExitCode == 0);
        int count = 5;
        void Pass(string label) => Console.WriteLine($"M9 修订通过 {++count}  {label}");
        void Case(string label, Func<string,string> change, int nodes, int edges, params string[] evidence)
        {
            var (data, report) = RoundTrip(change);
            Check(data.Nodes.Length == nodes && data.Links.Length == edges && evidence.All(report.Contains), label + "\n" + report);
            int skipped = report.Split('\n').Count(s => s.StartsWith("未转换 · ",StringComparison.Ordinal));
            Check(report.Contains($"未转换 {skipped} 项"),label);
            Pass(label);
        }
        void Reject(string label, Func<string,string> change, string reason = "作用域")
        {
            string path = FilePath("拒绝.knxproj");
            Fixture.ImportFile(path,change);
            var bytes = File.ReadAllBytes(path);
            var session = new ProjectSession();
            var editor = session.Editor;
            editor.Create("原工程");
            string work = FilePath(Guid.NewGuid()+".knxwork");
            editor.Save(work);
            editor.Apply(editor.Info("保留",""),true);
            editor.Save();
            var original = editor.Current;
            var index = session.Current;
            var pair = new[]{work,work+".bak"}.Select(File.ReadAllBytes).ToArray();
            try { editor.PreviewImport(path); throw new Exception("未拒绝 " + label); }
            catch (InvalidDataException e) { Check(e.Message.Contains(reason),e.Message); }
            Check(ReferenceEquals(editor.Current,original) && ReferenceEquals(session.Current,index) &&
                bytes.SequenceEqual(File.ReadAllBytes(path)) && pair[0].SequenceEqual(File.ReadAllBytes(work)) &&
                pair[1].SequenceEqual(File.ReadAllBytes(work+".bak")) && !File.Exists(work+".import.txt"));
            Pass(label);
        }

        Case("F01 完整与局部混用",s => s.Replace("GA-1 GA-2","P-1-0_GA-1 GA-2")
            .Replace("RefId=\"DI-1\"","RefId=\"P-1-0_DI-1\""),13,3,"位置 2/2","未转换 0 项");
        Case("F01 局部标识",s => s.Replace("P-1-0_",""),13,3,"位置 2/2","未转换 0 项");
        Case("F01 不带保留前缀的局部标识",s => s.Replace("P-1-0_","").Replace("DI-","dev").Replace("GA-","group"),13,3,"未转换 0 项");
        Reject("F01 其他工程组",s => Foreign(s,"P-2-0"));
        Reject("F01 其他工程设备",s => s.Replace("P-1-0_DI-","P-2-0_DI-"));
        Reject("F01 相近安装前缀",s => Foreign(s,"P-1-00"));
        Reject("F01 标识类型串用",s => s.Replace("P-1-0_DI-2","P-1-0_GA-22"));
        Reject("F01 长短声明冲突",s => s.Replace("P-1-0_GA-2","GA-1"));
        Reject("F01 异安装实例",s => s.Replace("RefId=\"O-1\"","Id=\"P-9-0_X\" RefId=\"O-1\""));
        Case("F01 异工程位置",s => s.Replace("RefId=\"DI-2\"","RefId=\"P-9-0_DI-2\""),13,3,"位置 1/2","引用不属于作用域");
        Case("F01 异安装引用",s => s.Replace("GA-1 GA-2","GA-1 P-1-1_GA-2"),13,1,"不属于当前作用域","关联 1/3");

        foreach (var v in new[]{"-1","256","9999999999999999999"," ","","1.0","0x14","１２","1e1"})
            Case($"F02 非法版本 [{v}]",s => s.Replace("ApplicationVersion=\"9\"",$"ApplicationVersion=\"{v}\""),
                13,0,"应用版本非法","未转换 5 项");
        foreach (var v in new[]{"0","255","0009","+9"," 9 "})
            Case($"F02 合法版本 [{v}]",s => s.Replace("ApplicationVersion=\"9\"",$"ApplicationVersion=\"{v}\""),
                13,3,"未转换 0 项");
        Case("F02 缺失",s => s.Replace("ApplicationVersion=\"9\"",""),13,0,"应用版本缺失");
        Case("F02 声明等值",s => SecondFlag(s,"ApplicationVersion=\"009\" ApplicationProgramRefId=\"APP\""),13,3);
        Case("F02 声明空值",s => SecondFlag(s,"ApplicationVersion=\"\""),13,2,"设备应用版本非法");
        Case("F02 声明不一致",s => SecondFlag(s,"ApplicationProgramRefId=\"APP2\""),13,2,"应用标识冲突");
        Case("F02 硬件应用声明",s => s.Replace("ApplicationProgramRef RefId","ApplicationProgramRef ApplicationVersion=\"8\" RefId"),
            13,0,"程序引用应用版本冲突");
        Case("F02 无法确认",s => s.Replace("Hardware2ProgramRefId=\"HP\"","Hardware2ProgramRefId=\"other\""),
            13,0,"版本无法确认");
        string Encoded(string s) => s.Replace("APP","M-1_A-000C-09-0001").Replace("\"HP\"","\"H_HP-000C-09-0001\"")
            .Replace("ApplicationVersion=","ApplicationNumber=\"12\" ApplicationVersion=");
        Case("F02 长标识一致",Encoded,13,3,"未转换 0 项");
        Case("F02 编码版本冲突",s => Encoded(s).Replace("09-0001","0A-0001"),13,0,"版本冲突");
        Case("F02 硬件后缀冲突",s => Encoded(s).Replace("HP-000C-09-0001","HP-000C-09-0002"),13,0,"版本冲突");
        Case("F02 应用号冲突",s => Encoded(s).Replace("Number=\"12\"","Number=\"13\""),13,0,"版本冲突");

        Case("F03 同定义同覆盖",s => Alias(s,"D"),13,3,"未转换 0 项");
        Case("F03 同定义不同 DPT",s => Alias(s,"D","DatapointType=\"DPST-5-1\""),13,0,"引用歧义","DPST-5-1");
        Case("F03 同定义不同位宽",s => Alias(s,"D","ObjectSize=\"8 Bit\""),13,0,"引用歧义","8 Bit");
        Case("F03 完整引用只取指定项",s => Alias(s).Replace("RefId=\"O-1\"","RefId=\"APP_O-1\""),13,3,"定义 D DPT");
        Case("F03 唯一直接短引用",s => s.Replace("APP_O-1","O-1"),13,3,"定义 D DPT");
        Case("F03 定义悬空",s => s.Replace("RefId=\"D\"","RefId=\"other\""),13,0,"缺少定义");
        var read = new ProjectSession();
        var path = FilePath("歧义.knxproj");
        Fixture.ImportFile(path,s => Alias(s));
        Check(await read.LoadAsync(path) && read.Current.Objects.All(o => !o.Complete && o.DefinitionId == "" &&
            o.Conflict.Contains("引用歧义")) && read.Current.Index!.Detail(2563)!.Problem.Contains("引用歧义"));
        Fixture.ImportFile(path,s => Alias(s,"D"));
        Check(await read.LoadAsync(path) && read.Current.Objects.All(o => o.Complete && o.DefinitionId == "D") &&
            read.Current.Index!.Detail(2563)!.Problem == "");
        Pass("F03 M6 只读拒绝歧义后合法恢复");

        foreach (string flag in new[]{"IsInterface","IsCoupler"})
        {
            foreach (string value in new[]{"true","1","false","0","TRUE","False","unknown","2",""})
            {
                bool ordinary = value is "false" or "0";
                Case($"F04 {flag}=[{value}]",s => SecondFlag(s,$"{flag}=\"{value}\""),ordinary?13:12,ordinary?3:2,
                    ordinary ? "未转换 0 项" : $"{flag}=“{value}”");
            }
        }
        Case("F04 明确普通设备和名称无关",s => SecondFlag(s.Replace("面板","接口耦合器"),"Type=\"Device\" IsCoupler=\"false\" IsInterface=\"0\""),13,3);
        Case("F04 普通类型与接口冲突",s => SecondFlag(s,"Type=\"Device\" IsInterface=\"true\""),12,2,"标志冲突");
        Case("F04 特殊类型与假值冲突",s => SecondFlag(s,"Type=\"Coupler\" IsCoupler=\"false\""),12,2,"标志冲突");
        Case("F04 双真冲突",s => SecondFlag(s,"IsInterface=\"1\" IsCoupler=\"true\""),12,2,"标志冲突");

        Case("F05 同名位置核算",s => s,13,3,"位置 2/2","来源节点 13/13","设备位置 P-1-0_DI-1 → R1 厅",
            "设备位置 P-1-0_DI-2 → S 窗边","未转换 0 项");
        Case("F05 设备无地址",s => s.Replace("Address=\"2\"",""),12,2,"未转换 4 项","位置 1/2","设备线路 P-1-0_DI-2 → L 未保留",
            "设备产品 P-1-0_DI-2 → P 未保留","设备应用 P-1-0_DI-2 → 硬件关联 HP → APP 版本 9 未保留","缺少物理地址");
        Case("F05 父级缺失",s => s.Replace("Type=\"Floor\"","Type=\"Other\""),9,3,"位置 0/2","未转换 6 项","目标空间未转换");
        Case("F05 部分关联",s => s.Replace("Address=\"2564\" Name=\"导入灯\" DatapointType=\"DPST-1-1\"",
            "Address=\"2564\" Name=\"导入灯\""),13,2,"静态对象 2/2","关联 2/3","未转换 1 项");
        Case("F05 重复别名不重复计损失",s => s.Replace("GA-1 GA-2","GA-1 P-1-0_GA-1"),13,1,
            "重复关联 1 次","关联 1/2","未转换 2 项");
        Reject("F05 重复有效位置拒绝",s => s.Replace("RefId=\"DI-2\"","RefId=\"P-1-0_DI-1\""),"重复或冲突位置");
        Case("F05 全部设备跳过",s => s.Replace("ProductRefId=","IsInterface=\"true\" ProductRefId="),
            11,0,"未转换 9 项","位置 0/2","关联 0/3","静态对象 0/2");
        Reject("F05 悬空位置的重复别名拒绝",s => s.Replace("<DeviceInstanceRef RefId=\"DI-2\"/>",
            "<DeviceInstanceRef RefId=\"DI-3\"/><DeviceInstanceRef RefId=\"P-1-0_DI-3\"/>"),"重复或冲突位置");
        Fixture.ImportFile(path,s => Foreign(s,"P-1-1"));
        Check(await read.LoadAsync(path) && read.Current.Project!.Groups.Length == 2 &&
            read.Current.Objects.All(o => o.GroupIds.IsEmpty) && read.Current.Warnings.Any(w => w.Contains("作用域")));
        Pass("F01 只读保留原始字段，跨安装组不解析");
        Console.WriteLine($"M9 第二轮专项 {count}/{count}");
    }

    // 仅限已知公开文件，独立按 XML 父级、地址及名称查找重开后的节点。
    private static void VerifyImportXml(string input, CheckedProject project, string report)
    {
        using var file = File.OpenRead(input);
        Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)) ==
            "15CFD093017C8F258D78674B0F964195E96485B3DAAB555587B238BDB49ED8C5");
        file.Position = 0;
        using var zip = new System.IO.Compression.ZipArchive(file);
        using var xml = zip.GetEntry("P-01D2/0.xml")!.Open();
        var root = System.Xml.Linq.XElement.Load(xml);
        var mapped = new Dictionary<string,Guid>();
        int relations = 0;
        foreach (var e in root.Descendants())
        {
            string tag = e.Name.LocalName;
            string Attr(string name) => (string?)e.Attribute(name) ?? "";
            if (tag == "ComObjectInstanceRef")
            {
                string group = Attr("Links"), obj = Attr("RefId");
                if (group == "GA-1")
                {
                    var link = project.Data.Links.Single();
                    Check(link.InstanceId == obj && link.SourceGroup == "P-01D2-0_" + group &&
                        mapped[link.SourceDevice] == link.Device && link.Definition.EndsWith("_O-4",StringComparison.Ordinal));
                }
                else Check(report.Contains($"/{obj} → {group} 缺失或超出"));
                relations++;
                continue;
            }
            Kind? kind = tag switch
            {
                "Area" => Kind.区域, "Line" => Kind.线路, "DeviceInstance" => Kind.设备, "Space" => Kind.建筑,
                "GroupRange" => e.Parent!.Name.LocalName == "GroupRange" ? Kind.中组 : Kind.主组,
                "GroupAddress" => Kind.组地址, _ => null
            };
            if (kind == null) continue;
            int number = kind switch
            {
                Kind.建筑 => 0, Kind.主组 => int.Parse(Attr("RangeStart")) / 2048,
                Kind.中组 => int.Parse(Attr("RangeStart")) / 256 % 8,
                Kind.组地址 => int.Parse(Attr("Address")) % 256, _ => int.Parse(Attr("Address"))
            };
            var parent = mapped.GetValueOrDefault((string?)e.Parent!.Attribute("Id") ?? "");
            var node = project.Data.Nodes.Single(n => n.Kind == kind && n.Parent == parent && n.Number == number);
            Check(node.Name == (Attr("Name") == "" ? "[未命名设备]" : Attr("Name")) &&
                node.Model == Attr("ProductRefId") && report.Contains($"{kind} {Attr("Id")} → {node.Id} "));
            if (kind == Kind.组地址) Check(project.Address(node) == int.Parse(Attr("Address")));
            mapped.Add(Attr("Id"),node.Id);
        }
        var saved = project.Data.Links.Single();
        Check(mapped.Count == 18 && mapped.Values.Distinct().Count() == 18 &&
            mapped[saved.SourceGroup] == saved.Group && relations == 7 && report.Contains("未转换 12 项"));
        Console.WriteLine("Test2 原始 XML 与正式重开工程 18/18 节点及 7/7 来源关系结果一致");
    }
}
