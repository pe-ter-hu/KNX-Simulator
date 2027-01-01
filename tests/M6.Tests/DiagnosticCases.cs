using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.Projects;
using Knx.ViewModels;
using static Knx.Application.DiagnosticState;

internal static partial class Program
{
    private sealed class LabTime : TimeProvider, IProgrammingTimestamp
    {
        public ref readonly long Timestamp => ref Now;
        public long Now;
        public override long GetTimestamp() => Now;
        public override long TimestampFrequency => 1000;
    }

    private static async Task DiagnosticCases()
    {
        int count = 0;
        void Pass(string label) => Console.WriteLine($"M12 通过 {++count}  {label}");
        string file = FilePath("诊断.knxwork"), folder = FilePath("诊断产品");
        var editor = Manual(file);
        var device = editor.Current!.Data.Nodes.Single(n => n.Kind == Kind.设备);
        var original = File.ReadAllBytes(file);
        string Journal() => FilePath(Guid.NewGuid().ToString());
        DiagnosticLab Lab(LabCase scenario = LabCase.单设备,string? journal=null,TimeProvider? clock=null) =>
            new(editor,device.Id,folder,journal??Journal(),()=>true,scenario,clock);
        static bool Yes(string _) => true;
        DiagnosticRequest probe = new(DiagnosticStep.在线检查,DiagnosticPort.本机模拟,"1.1.1","1.1.3","1.1.2","SIM-01",true);
        var scan = probe with {Step=DiagnosticStep.线路扫描};
        var identify = probe with {Step=DiagnosticStep.编程模式};
        var write = probe with {Step=DiagnosticStep.写入模拟地址};
        var recover = probe with {Step=DiagnosticStep.恢复核对};
        var lab = Lab();
        foreach (var port in new[]{DiagnosticPort.Tunneling,DiagnosticPort.Routing,DiagnosticPort.USB})
            foreach (var step in Enum.GetValues<DiagnosticStep>())
                Check(await lab.RunAsync(probe with { Port=port,Step=step },Yes)==接口不支持);
        Check(lab.Reads+lab.Writes==0);
        Pass("三种接口逐操作拒绝");
        foreach (var bad in new[]{"1.1.0","1.1.01","1.2.1","0.0.0","1.1.254","1.1.255","1.1.256","1/1/1","+1.1.1"})
            Check(await lab.RunAsync(scan with {Start=bad},Yes)==请求被拒绝);
        Check(await lab.RunAsync(scan with {Start="1.1.4"},Yes)==请求被拒绝 && lab.Reads==0);
        Pass("范围与拓扑");
        Check(await lab.RunAsync(probe,Yes)==已响应 && lab.Report.Contains("SIM-01"));
        Pass("单设备响应");
        foreach (var scenario in new[]{LabCase.无设备,LabCase.多个编程设备,LabCase.重复地址,
            LabCase.身份不全,LabCase.身份不符,LabCase.编程关闭})
        {
            lab = Lab(scenario);
            Check(await lab.RunAsync(identify,Yes) is 状态未知 or 未响应);
            Check(await lab.RunAsync(write,Yes)==请求被拒绝 && lab.Writes==0);
            Pass(scenario.ToString());
        }
        lab = Lab(LabCase.地址占用);
        Check(await lab.RunAsync(identify,Yes)==已响应 && await lab.RunAsync(write,Yes)==请求被拒绝 && lab.Writes==0);
        Pass("模拟占址");
        lab = Lab();
        Check(await lab.RunAsync(scan with {Authorized=false},Yes)==请求被拒绝 &&
            await lab.RunAsync(scan,_=>false)==未执行 && lab.Reads==0);
        Pass("无授权或拒绝预览");
        var clock = new LabTime();
        lab = Lab(clock:clock);
        Check(await lab.RunAsync(identify,Yes)==已响应);
        Check(await lab.RunAsync(write,_=>{clock.Now+=60000;return true;})==请求被拒绝 && lab.Writes==0);
        Pass("一次确认过期");
        var vm = new DiagnosticViewModel(editor,device.Id,folder,Journal(),()=>true);
        vm.Authorized=true;
        vm.Confirm=_=>{ vm.Port=DiagnosticPort.USB;vm.Port=DiagnosticPort.本机模拟;return true; };
        vm.Probe.Execute(null);
        await vm.Pending;
        Check(!vm.Authorized && vm.Report.Contains("模拟查询 0"));
        Pass("界面接口切回不能复用预览");
        foreach (var scenario in new[]{LabCase.超时,LabCase.迟到,LabCase.乱序,LabCase.重复响应,LabCase.断线})
        {
            lab=Lab(scenario);
            var state=await lab.RunAsync(probe,Yes);
            Check(state==(scenario switch { LabCase.断线=>通信异常, LabCase.重复响应=>已响应, _=>通信超时 }));
            Check(lab.Reads==1 && lab.Writes==0);
            if(scenario==LabCase.重复响应) Check(lab.Report.Contains("忽略") && lab.Report.Contains("响应设备 1"));
            Pass(scenario.ToString());
        }
        lab=Lab();
        using(var cts=new CancellationTokenSource())
        {
            var task=lab.RunAsync(scan,Yes,cts.Token);
            Check(await lab.RunAsync(probe,Yes)==请求被拒绝);
            cts.Cancel();
            Check(await task==用户取消 && lab.Reads==1 && lab.Writes==0);
        }
        Pass("跨步骤互斥与取消");
        foreach (var scenario in new[]{LabCase.写前变化,LabCase.写入拒绝,LabCase.回读超时,LabCase.旧址冲突,
            LabCase.回读身份错误,LabCase.写后断线,LabCase.单设备})
        {
            var journal=Journal();
            lab=Lab(scenario,journal);
            Check(await lab.RunAsync(identify,Yes)==已响应);
            Check(await lab.RunAsync(write,Yes)==(scenario switch
            {
                LabCase.写前变化=>请求被拒绝, LabCase.写入拒绝=>执行失败, LabCase.单设备=>回读确认成功,
                LabCase.旧址冲突 or LabCase.回读身份错误=>需要人工恢复, _=>结果不确定
            }),lab.Report);
            int expected=scenario is LabCase.写前变化 or LabCase.写入拒绝?0:1;
            Check(lab.Writes==expected && lab.NeedsRecovery==(expected==1 && scenario!=LabCase.单设备));
            if(scenario==LabCase.单设备) Check(lab.Reads==4 && lab.Report.Contains("工程 1.1.1 → 模拟 1.1.2"));
            Check(await lab.RunAsync(write,Yes)==请求被拒绝 && lab.Writes==expected);
            if(lab.NeedsRecovery)
            {
                var restarted=Lab(scenario,journal);
                Check(restarted.State==需要人工恢复 && restarted.Reads+restarted.Writes==0);
                Check(await restarted.RunAsync(recover,Yes)==需要人工恢复 && restarted.Writes==0);
            }
            Pass(scenario+" · 交付次数、恢复凭据与禁止重发");
        }
        lab=Lab();
        using(var cancel=new CancellationTokenSource())
        {
            Check(await lab.RunAsync(identify,Yes)==已响应);
            Check(await lab.RunAsync(write,Yes,cancel.Token,(n,_)=>{if(n==1)cancel.Cancel();})==结果不确定);
            Check(await lab.RunAsync(recover,Yes)==回读确认成功 && lab.Writes==1 && !lab.NeedsRecovery);
        }
        Pass("提交后取消，仅手动回读");
        lab=Lab();
        Check(await lab.RunAsync(scan,Yes)==已响应 && lab.Reads==3 && lab.Writes==0 &&
            lab.Report.Contains("1.1.3") && !lab.Report.Contains("1.1.4"));
        Pass("扫描范围与次数");
        foreach (var port in new[]{DiagnosticPort.监听独占,DiagnosticPort.离线回放})
            Check(await lab.RunAsync(write with {Port=port},Yes)==接口不支持 && lab.Writes==0);
        Pass("独占与回放禁发");
        string report=FilePath("报告.txt");
        lab.Export(report);
        try { lab.Export(report); throw new Exception("覆盖了报告"); } catch(IOException) {}
        try { lab.Export(file); throw new Exception("允许覆盖工程"); } catch(InvalidOperationException) {}
        Check(File.ReadAllText(report)==lab.Report && original.SequenceEqual(File.ReadAllBytes(file)) && !editor.Dirty);
        Pass("报告新建、覆盖拒绝与工程字节保护");
        lab=Lab();
        Check(await lab.RunAsync(probe,_=>{editor.Open(file);return true;})==请求被拒绝 && lab.Reads==0);
        Pass("同工程重开使确认失效");
        var extra=Insert(editor,Kind.设备,"另一设备",device.Parent,2);
        lab=Lab();
        Check(await lab.RunAsync(identify,Yes)==已响应 && await lab.RunAsync(write,Yes)==请求被拒绝 &&
            lab.Report.Contains("工程地址冲突") && lab.Writes==0);
        editor.Apply(editor.Undo(),true);
        Check(!editor.Current!.Data.Nodes.Any(n=>n.Id==extra.Id) && lab.Writes==0);
        Pass("工程重复地址与撤销隔离");
        editor.Save();
        var package=FilePath("诊断.knxprod");
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml()));
        var db=ProductLibrary.Open(folder);
        db=db.Commit(db.PreviewImport(package),true);
        var p=editor.Current!;
        lab=Lab();
        db=db.Commit(db.PreviewBind(p,device.Id,db.Entries.Single()),true,p);
        Check(await lab.RunAsync(probe,Yes)==请求被拒绝 && lab.Reads==0);
        var draft=DeviceDraft.Open(p,p.Get(device.Id),db,package).Set("S","42");
        editor.Apply(editor.Configure(draft),true);
        editor.Save(confirmUpgrade:true);
        byte[] saved=File.ReadAllBytes(file);
        lab=Lab();
        var key=db.Entries.Single().Key;
        Check(lab.Review.Compare(1,[new(1,"SIM-01",true,key with { Version=250 })],"SIM-01")=="产品版本不一致");
        Check(await lab.RunAsync(identify,Yes)==状态未知 && await lab.RunAsync(write,Yes)==请求被拒绝);
        Check(saved.SequenceEqual(File.ReadAllBytes(file)) && FormatOnDisk(file)==(3,true,1) &&
            db.Binding(editor.Current!,device.Id)?.Key==key && !editor.Dirty);
        Pass("固定引用变化、版本不一致与 v3 配置保护");
        var offline=new OfflineWorkspace(new SampleSource());
        offline.Projects.Editor.Open(file);
        Check(offline.Open(Mode.Link,true,true));
        offline.Record(MonitorKind.Group,true);
        offline.Record(MonitorKind.Bus,true);
        Check(offline.Advance(offline.Current!,1));
        var bus=offline.Bus.Visible().Single();
        var group=offline.Group.Visible().Single();
        lab=new(offline.Projects.Editor,device.Id,folder,Journal(),()=>true);
        int tx=offline.Tx;
        Check(await lab.RunAsync(scan,Yes)==已响应 && offline.Tx==tx &&
            ReferenceEquals(bus,offline.Bus.Visible().Single()) && ReferenceEquals(group,offline.Group.Visible().Single()));
        Pass("双监视器历史原对象与发送计数隔离");
        Check(await lab.RunAsync(probe,_=>{offline.Projects.Editor.Create("另一工程",true);return true;})==请求被拒绝 &&
            lab.Reads==3 && lab.Writes==0);
        Pass("切换工程时拒绝旧预览");
        Console.WriteLine($"M12 本机专项 {count}/{count}，不含实物。");
    }
}
