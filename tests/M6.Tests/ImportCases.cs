using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Projects;

internal static partial class Program
{
    private sealed class StopImport(CancellationTokenSource job) : IProgress<int>
    {
        public void Report(int value) { if (value > 0) job.Cancel(); }
    }

    private static async Task ImportCases()
    {
        int count = 0;
        void Pass(string label) => Console.WriteLine($"M9 通过 {++count}  {label}");
        string path = FilePath("导入.knxproj"), target = FilePath("导入.knxwork"), copy = FilePath("乙.knxwork");
        var port = new Port();
        await using var w = new OnlineWorkspace(port,new(Transport.Usb,"usb"));
        w.Connect();
        var stream = await port.Ready;
        await WaitForRecording(w);
        w.Record(MonitorKind.Group,true);
        w.Record(MonitorKind.Bus,true);
        byte[] frame = Convert.FromHexString("2900BCE011010A03010081");
        async Task Receive(int number)
        {
            stream.Deliver(Direction.RX,RawFormat.cEMI,frame,0,frame.Length);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (w.Group.Appended < number || w.Bus.Appended < number) await Task.Delay(2,stop.Token);
        }
        var session = w.Projects;
        var editor = session.Editor;
        Check(await session.LoadAsync(A));
        var original = session.Current;
        await Receive(1);

        ImportDraft Preview(Func<string,string>? change = null)
        {
            Fixture.ImportFile(path,change);
            return editor.PreviewImport(path);
        }
        void Reject(Action run,string contains = "")
        {
            var before = editor.Current;
            var snapshot = session.Current;
            var name = editor.FileName;
            bool dirty = editor.Dirty;
            try { run(); }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or OperationCanceledException)
            {
                Check(e.Message.Contains(contains) && ReferenceEquals(before,editor.Current) &&
                    ReferenceEquals(snapshot,session.Current) && editor.FileName == name && editor.Dirty == dirty,e.Message);
                return;
            }
            throw new Exception("应拒绝且保留工程 " + contains);
        }

        var draft = Preview();
        var data = draft.Source.Candidate;
        Check(data.Name == "客厅🌱" && data.Nodes.Length == 13 && data.Links.Length == 3 &&
            session.Current == original && editor.Current == null && !File.Exists(target));
        Pass("ETS5 /20 合法 Unicode、仅预览");
        var candidate = new CheckedProject(data);
        var devices = data.Nodes.Where(n => n.Kind == Kind.设备).ToArray();
        Check(candidate.Get(devices[0].Location).Kind == Kind.房间 && candidate.Get(devices[1].Location).Kind == Kind.空间 &&
            candidate.PathOf(candidate.Get(devices[1].Location)) == "楼 › 层 › 厅 › 窗边");
        Pass("建筑楼层同名房间及空间");
        Check(devices[0].Name == devices[1].Name && devices[0].Id != devices[1].Id &&
            candidate.Address(devices[0]) == 4353 && candidate.Address(devices[1]) == 4354);
        Pass("同名设备、线路与物理地址");
        Check(data.Links.Count(l => l.Device == devices[0].Id) == 2 &&
            data.Links.Count(l => l.Group == data.Links[0].Group) == 2 &&
            data.Links.All(l => l.Digest == draft.Source.Digest && l.Version == "9" && l.Definition == "D" && l.Bits == 1));
        Pass("一对多、多对一与来源定义");
        Check(draft.Description.Contains("关联 3/3") && draft.Description.Contains(devices[1].Id.ToString()) &&
            draft.Description.Contains("P-1-0_DI-2") && draft.Description.Contains("原组层级 2/2"));
        Pass("差异数量及对象追踪");
        editor.ApplyImport(draft,target,false);
        Check(ReferenceEquals(session.Current,original) && !File.Exists(target) && !File.Exists(target+".import.txt"));
        Pass("拒绝零变更");
        using var job = new CancellationTokenSource();
        Reject(() => editor.PreviewImport(path,job.Token,new StopImport(job)));
        Check(job.IsCancellationRequested);
        Reject(() => editor.ApplyImport(draft,target,true,job.Token));
        Pass("读取中取消和提交前取消");
        var bytes = File.ReadAllBytes(path);
        File.AppendAllText(path,"x");
        Reject(() => editor.ApplyImport(draft,target,true),"源文件");
        File.WriteAllBytes(path,bytes);
        Pass("预览后源文件变化");
        File.WriteAllText(target+".lock","lock");
        Reject(() => editor.ApplyImport(draft,target,true));
        Check(!File.Exists(target) && !File.Exists(target+".import.txt"));
        File.Delete(target+".lock");
        Pass("提交失败清理报告");
        File.WriteAllText(target+".import.txt","原报告");
        Reject(() => editor.ApplyImport(draft,target,true));
        Check(!File.Exists(target) && File.ReadAllText(target+".import.txt") == "原报告");
        File.Delete(target+".import.txt");
        Pass("报告路径碰撞");
        editor.ApplyImport(draft,target,true);
        Check(File.ReadAllBytes(path).SequenceEqual(bytes) && File.ReadAllText(target+".import.txt") == draft.Description &&
            !editor.Dirty && editor.Current!.Data.Id == data.Id && session.Current.Index!.Candidates(2563) == "1.001");
        Pass("独立保存、报告及源文件保护");
        await Receive(2);
        editor.Open(target);
        Check(editor.Current!.Data.Nodes.SequenceEqual(data.Nodes) && editor.Current.Data.Links.SequenceEqual(data.Links));
        Pass("重开保持身份与关联");
        var again = editor.PreviewImport(path);
        Check(again.Description.Contains("重复来源") && again.Description.Contains("同址 4") &&
            again.Source.Candidate.Id != data.Id);
        var saved = File.ReadAllBytes(target);
        Reject(() => editor.ApplyImport(again,target,true));
        Check(saved.SequenceEqual(File.ReadAllBytes(target)));
        Pass("同一文件重复导入与原件保护");
        var revision = Preview(s => s.Replace("导入灯","修订灯"));
        Check(revision.Description.Contains("不同修订"));
        Pass("相同 Guid 不同修订");
        editor.Apply(editor.Info("新名称","说明"),true);
        Reject(() => editor.ApplyImport(revision,copy,true));
        Reject(() => editor.PreviewImport(path));
        editor.Save();
        Reject(() => editor.ApplyImport(revision,copy,true),"变化");
        Pass("脏工作区及过期预览");
        Check(ProjectStore.Read(target+".bak").Data.Id == data.Id);
        editor.Open(target+".bak",recover:true);
        Check(editor.Current!.Data.Name == data.Name && editor.Current.Data.Id != data.Id);
        editor.Open(target,true);
        Pass("编辑后备份恢复为副本");
        var other = Preview(s => s.Replace("4e7e1af4","5e7e1af4").Replace("导入灯","另一灯"));
        editor.ApplyImport(other,copy,true);
        Check(editor.Current!.Data.Id != data.Id && editor.Current.Data.Nodes.All(n => data.Nodes.All(old => old.Id != n.Id)));
        Pass("不同工程相同地址完全隔离");
        await Receive(3);
        foreach (var (old,value,label) in new[]
        {
            ("project/20","project/99","未知 Schema"), ("5.7.1.0","6.1.0","未知工具版本"),
            ("Name=\"客厅🌱\"","Password=\"test\"","受保护工程"),
            ("Address=\"2\"","Address=\"1\"","物理地址重复"), ("Address=\"2\"","Address=\"256\"","物理地址越界"),
            ("Address=\"2564\"","Address=\"2563\"","组地址重复"), ("Address=\"2564\"","Address=\"65536\"","组址越界"),
            ("Address=\"2564\"","Address=\"3000\"","组范围冲突"), ("Id=\"R2\"","Id=\"R1\"","重复空间身份"),
            ("Id=\"P-1-0_DI-2\"","Id=\"P-1-0_DI-1\"","重复设备身份"), ("RefId=\"DI-2\"","RefId=\"DI-1\"","位置重复")
        })
        {
            Reject(() => Preview(s => s.Replace(old,value)));
            Pass(label);
        }
        Reject(() => Preview(s => s.Replace("2048","0").Replace("4095","2047").Replace("2560","0")
            .Replace("2815","255").Replace("2563","0").Replace("2564","1")),"保留地址");
        Pass("保留组地址");
        foreach (string style in new[]{"TwoLevel","Free"})
        {
            var alt = Preview(s => s.Replace("ThreeLevel",style));
            var p = new CheckedProject(alt.Source.Candidate);
            Check(p.Data.Nodes.Where(n => n.Kind == Kind.组地址).Select(n => (int)p.Address(n)).SequenceEqual([2563,2564]) &&
                alt.Description.Contains("按相同 16 位数值") && alt.Description.Contains(style == "Free" ? "2563 = 2563" : "1/515 = 2563"));
            Pass(style+" 数值不变");
        }
        foreach (var (old,value,edges,label) in new[]
        {
            ("DPST-1-1","","0","DPT 缺失"), ("Name=\"导入灯\" DatapointType=\"DPST-1-1","Name=\"导入灯\" DatapointType=\"DPST-5-1","0","组 DPT 冲突"),
            ("1 Bit","8 Bit","0","定义位宽不符"), ("Links=","ObjectSize=\"1 Byte\" Links=","0","实例位宽冲突"),
            ("ProductRefId=\"P\"","ProductRefId=\"无\"","0","产品缺失"), ("ApplicationVersion=\"9\"","","0","应用版本缺失"),
            ("ProductRefId=","ApplicationVersion=\"8\" ProductRefId=","0","应用版本冲突"),
            ("GA-1 GA-2","GA-1 GA-X","1","悬空引用"), ("GA-1 GA-2","GA-1 GA-1","1","重复关联"),
            ("Type=\"Floor\"","Type=\"Other\"","3","缺级孤立空间"), ("Address=\"2\"","Address=\"0\"","2","耦合器"),
            ("Address=\"2\"","","2","无地址设备")
        })
        {
            var partial = Preview(s => s.Replace(old,value));
            Check(partial.Source.Candidate.Links.Length.ToString() == edges && partial.Description.Contains("未转换 · "),label);
            Pass(label);
        }
        Reject(() => Preview(s => s.Replace("ThreeLevel","Free").Replace("4095","65536")),"越界");
        Reject(() => Preview(s => s.Replace("<Installations>","<Locations/><Installations>")),"位置数据");
        Pass("非三级范围越界与错层位置");
        var version = Preview(s => s.Replace("5.7.1.0","5.7.2.3"));
        Check(version.Description.Contains("未获公开实样验证") && version.Description.Contains("5.7.2.3"));
        Pass("其他 5.7 构建明确部分支持");
        var empty = Preview(s => s.Contains("<Installation>") ?
            s[..s.IndexOf("<Installation>",StringComparison.Ordinal)]+"<Installation/></Installations></Project></KNX>" : s);
        Check(empty.Source.Candidate.Nodes.IsEmpty && empty.Description.Contains("无拓扑"));
        Pass("空安装");
        File.WriteAllText(path,"bad");
        Reject(() => editor.PreviewImport(path));
        using (var large = File.Create(path)) large.SetLength(33*1024*1024);
        Reject(() => editor.PreviewImport(path),"32 MiB");
        Pass("截断及大文件限制");
        Reject(() => editor.ApplyImport(draft,FilePath("复用.knxwork"),true));
        Check(session.Current.Index!.Target(2563) == "另一灯");
        await Receive(4);
        editor.Close();
        Check(ReferenceEquals(original,session.Current));
        await Receive(5);
        foreach (var page in new[]{w.Group,w.Bus})
            Check(page.Visible().Select(r => r.Interpretation.TargetName).SequenceEqual(["甲灯","导入灯","另一灯","另一灯","甲灯"]));
        Pass("双页历史、异常保旧及关闭恢复");
        Check(port.Sends == 0 && w.Tx == 0 && w.Rx == 5 && w.Parsed == 5 && w.Dropped == 0);
        Pass("模拟在线零隐式发送");
        Console.WriteLine($"M9 专项 {count}/{count}");
    }
}
