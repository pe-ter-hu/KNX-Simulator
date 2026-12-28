using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static readonly string[] Flags = ["WriteFlag", "ReadFlag", "CommunicationFlag", "TransmitFlag",
        "UpdateFlag", "ReadOnInitFlag"];

    private static string Candidates(string xml, string expanded, string direct) => xml.Replace(
        """<ComObjectRef Id="APP_O-1" RefId="D"/>""",
        $"""<ComObjectRef Id="APP_O-1" RefId="D" {expanded}/><ComObjectRef Id="O-1" RefId="D" {direct}/>""");

    // 只调用第二轮已有的正式入口，使同一组用例能在新旧源码上直接运行。
    private static async Task ReferenceProbes()
    {
        int passed = 0;
        foreach (string flag in Flags)
        {
            string path = FilePath(flag + ".knxproj");
            string Transform(string xml) => Candidates(xml, $"{flag}=\"Enabled\"", $"{flag}=\"Disabled\"");
            Fixture.ImportFile(path, Transform);
            var session = new ProjectSession();
            Check(await session.LoadAsync(path));
            var snapshot = session.Current;
            var refs = snapshot.Project!.Programs["APP"].References;
            Check(refs.Count == 2 && refs["O-1"].Base == "D" && refs["APP_O-1"].Base == "D" &&
                snapshot.Objects.Length == 2 && snapshot.Objects.Sum(o => o.GroupIds.Length) == 3);
            int complete = snapshot.Objects.Count(o => o.Complete);
            var (data, report) = RoundTrip(Transform);
            bool conflict = report.Contains("引用歧义");
            Console.WriteLine($"F03 {flag} 完整 {complete}/2 重开关联 {data.Links.Length}/3 歧义 {conflict}");
            if (complete == 0 && data.Nodes.Length == 13 && data.Links.Length == 0 && conflict &&
                snapshot.Objects.All(o => o.Conflict.Contains(flag) && o.DefinitionId == "") &&
                snapshot.Index!.Detail(2563)!.Problem.Contains(flag) && snapshot.Warnings.Any(w => w.Contains(flag)) &&
                report.Contains("应用 APP") && report.Contains("APP_O-1 → D") && report.Contains("O-1 → D") &&
                report.Contains($"{flag} [O-1=“Disabled”, APP_O-1=“Enabled”]") &&
                report.Contains("静态对象 0/2") && report.Contains("关联 0/3") && report.Contains("未转换 5 项") &&
                report.Split('\n').Count(s => s.StartsWith("未转换 · ", StringComparison.Ordinal) && s.Contains(flag)) == 5)
                passed++;
        }
        Console.WriteLine($"M9 F03 六标志对照 {passed}/6");
        if (passed != 6) Environment.ExitCode = 1;
    }

    private static async Task ReferenceCases()
    {
        await ReferenceProbes();
        Check(Environment.ExitCode == 0);
        int count = Flags.Length;
        void Pass(string name) => Console.WriteLine($"M9 F03 通过 {++count}  {name}");
        void Verify(string name, Func<string,string> transform, params string[] conflicts)
        {
            var (data, report) = RoundTrip(transform);
            bool ok = conflicts.Length == 0;
            Check(data.Nodes.Length == 13 && data.Links.Length == (ok ? 3 : 0) &&
                report.Contains("引用歧义") == !ok && report.Contains(ok ? "未转换 0 项" : "未转换 5 项") &&
                report.Split('\n').Count(s => s.StartsWith("未转换 · ", StringComparison.Ordinal)) == (ok ? 0 : 5)
                && conflicts.All(report.Contains), name + "\n" + report);
            Pass(name);
        }
        void Pair(string name, string expanded, string direct, params string[] conflicts) =>
            Verify(name, s => Candidates(s, expanded, direct), conflicts);
        foreach (var flag in Flags)
        {
            string on = $"{flag}=\"Enabled\"", off = $"{flag}=\"Disabled\"";
            Pair(flag + " 一致", on, on);
            Pair(flag + " 对调", off, on, $"{flag} [O-1=“Enabled”, APP_O-1=“Disabled”]");
            Pair(flag + " 缺失", "", off, $"{flag} [O-1=“Disabled”, APP_O-1=缺失]");
        }
        const string write = "WriteFlag=\"Enabled\"", blocked = "WriteFlag=\"Disabled\"";
        const string type = "ObjectSize=\"1 Bit\" DatapointType=\"DPST-1-1\" ";
        Pair("类型与长度相同，多标志冲突", type + write + " ReadFlag=\"Disabled\"",
            type + blocked + " ReadFlag=\"Enabled\"", "WriteFlag [O-1=“Disabled”", "ReadFlag [O-1=“Enabled”");
        Pair("属性重排", "Priority=\"Low\" " + write + " " + type, type + write + " Priority=\"Low\"");
        Pair("等价布尔", "MayRead=\"1\" WriteFlagLocked=\"false\"", "MayRead=\"true\" WriteFlagLocked=\"0\"");
        Pair("未知属性相同", "Vendor=\"甲\"", "Vendor=\"甲\"");
        Pair("空值与缺失", "FunctionText=\"\"", "", "FunctionText [O-1=缺失, APP_O-1=“”]");
        Pair("命名空间前缀可变", "xmlns:x=\"urn:test\" x:Id=\"v\"", "xmlns:y=\"urn:test\" y:Id=\"v\"");
        Pair("命名空间不同", "xmlns:x=\"urn:a\" x:Id=\"v\"", "xmlns:x=\"urn:b\" x:Id=\"v\"", "{urn:a}Id", "{urn:b}Id");
        Pair("控制字符不插入报告行", "Extra=\"甲&#10;乙\"", "Extra=\"甲\"", "甲\\n乙");
        foreach (var (key, a, b) in new (string,string,string)[] {
            ("Name","甲","乙"), ("Text","甲","乙"), ("Tag","A","B"), ("FunctionText","开","关"),
            ("Priority","Low","High"), ("TextParameterRefId","P1","P2"), ("InternalDescription","A","B"),
            ("Roles","A","B"), ("SecurityRequired","None","Auth"), ("MayRead","true","false"),
            ("ReadFlagLocked","1","0"), ("WriteFlagLocked","1","0"), ("TransmitFlagLocked","1","0"),
            ("UpdateFlagLocked","1","0"), ("ReadOnInitFlagLocked","1","0"), ("Semantics","A","B"),
            ("ObjectSize","1 Bit","8 Bit"), ("DatapointType","DPST-1-1","DPST-5-1"), ("Vendor","A","B") })
            Pair(key + " 差异", $"{key}=\"{a}\"", $"{key}=\"{b}\"", $"{key} [O-1=“{b}”, APP_O-1=“{a}”]");
        string Inherit(string s, string value) => Candidates(s, value, "").Replace("<ComObject Id=", "<ComObject " + write + " Id=");
        Verify("继承与显式一致", s => Inherit(s,write));
        Verify("继承与显式冲突", s => Inherit(s,blocked), "WriteFlag [O-1=缺失, APP_O-1=“Disabled”] 缺失侧继承 “Enabled”");
        Verify("唯一直接", s => s.Replace("APP_O-1","O-1"));
        Verify("唯一展开", s => s);
        Verify("两候选下明确指定完整引用", s => Candidates(s,write,blocked).Replace("RefId=\"O-1\"","RefId=\"APP_O-1\""));
        Verify("不同定义", s => Alias(s), "定义不同", "RefId [O-1=“D2”, APP_O-1=“D”]");
        var (mixed, summary) = RoundTrip(s => Candidates(s,write,blocked)
            .Replace("RefId=\"O-1\" Links=\"GA-1\"", "RefId=\"APP_O-1\" Links=\"GA-1\""));
        Check(mixed.Links.Length == 1 && mixed.Links[0].Device == mixed.Nodes.Single(n => n.Kind == Kind.设备 &&
            n.Number == 2).Id && summary.Contains("静态对象 1/2") && summary.Contains("关联 1/3") && summary.Contains("未转换 3 项"));
        Pass("同一应用内显式引用与歧义短引用隔离");
        foreach (bool conflict in new[]{true,false})
        {
            var session = new ProjectSession();
            string path = FilePath("只读核对.knxproj"), target = FilePath(Guid.NewGuid()+".knxwork");
            Fixture.ImportFile(path,s => Candidates(s,write,conflict ? blocked : write));
            Check(await session.LoadAsync(path));
            var original = session.Current;
            var editor = session.Editor;
            var preview = editor.PreviewImport(path);
            Check(ReferenceEquals(original, session.Current));
            editor.ApplyImport(preview,target,true);
            var before = editor.Current!;
            var device = before.Data.Nodes.Single(n => n.Kind == Kind.设备 && n.Number == 1);
            if (conflict)
            {
                try { editor.Match(device); throw new Exception("不应通过歧义核对"); }
                catch (InvalidDataException e) { Check(e.Message.Contains("来源关联不完整或冲突")); }
                Check(ReferenceEquals(editor.Current,before) && !editor.Dirty && before.Data.Links.IsEmpty);
            }
            else
            {
                editor.Apply(editor.Detach(device),true);
                editor.Apply(editor.Match(editor.Current!.Get(device.Id)),true);
                Check(editor.Current!.Data.Links.Length == 3);
            }
            editor.Close(true);
            Check(session.Current.Project == original.Project && session.Current.Objects.All(o => o.Complete != conflict));
            Pass(conflict ? "M8 拒绝歧义并恢复只读来源" : "M8 等价引用可重新匹配");
        }
        Console.WriteLine($"M9 第三轮专项 {count}/{count}");
    }
}
