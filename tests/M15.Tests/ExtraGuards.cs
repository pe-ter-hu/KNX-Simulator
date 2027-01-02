using Knx.Linkage;
using Knx.Simulation;
using Knx.Projects;

internal static partial class Program
{
    private static async Task ExtraGuards()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Root.FullName,"独立"));
        var f = new Inputs();
        var doc = new MappingDocument(folder.FullName);
        var route = f.Catalog.Map(f.Feedback,f.A,Flow.虚拟至实物,100);
        doc.Open();
        doc.Save(f.Catalog,[route]);
        var scope = new Boundary(folder.FullName,Fence,doc.IsCurrent);
        await using var first = await LinkageRun.StartAsync(f.Catalog,FleetMode.混合,scope,doc.Open(),Start);
        Require(first.Authorize(route.Id,true) && first.Request(f.Power,1));
        await first.FlushAsync();
        Require(first.Pending == 1);
        var second = new MappingDocument(folder.FullName);
        second.Open();
        second.Save(f.Catalog,[],true);
        first.Advance(100);
        await first.FlushAsync();
        Row("磁盘解除","另一窗口删除待交付映射","False/0/0/0",$"{first.Active}/{first.Pending}/{first.Calls}/{first.Tx}",first);
        var inactive = f.Lamp with { Fault = Failure.离线 };
        var devices = new Catalog(f.Project,Configuration.Empty.Add(inactive));
        await using var offline = await LinkageRun.StartAsync(devices,FleetMode.混合,new(folder.FullName,Fence,()=>true),[route],Start);
        Row("初始离线","加载离线灯具","离线/False/False",
            $"{offline.State(f.Feedback).Health}/{offline.Authorize(route.Id,true)}/{offline.Request(f.Power,1)}",offline);
        offline.SetOnline(devices.Points[f.Power].Owner,true);
        Require(offline.Request(f.Power,1));
        await offline.FlushAsync();
        Row("恢复无继承","恢复后控制","1/0/False",
            $"{offline.State(f.Feedback).Simulated?.Value?.Number}/{offline.Tx}/{offline.Allowed(route.Id)}",offline);
        await using var cancellable = await LinkageRun.StartAsync(f.Catalog,FleetMode.混合,new(folder.FullName,Fence,()=>true));
        Require(cancellable.Request(f.B,1,true,delayMs:500));
        await cancellable.FlushAsync(new CancellationToken(true));
        Row("延时前取消","尚未到期","0/0/False",$"{cancellable.Pending}/{cancellable.Tx}/{cancellable.Active}",cancellable);
        foreach (string name in new[] { "Transactions-Offline","Transactions-Sim","M12-Lab" })
        {
            var root = Path.Combine(folder.FullName,name);
            await using var r = await LinkageRun.StartAsync(f.Catalog,FleetMode.混合,new(root,Fence,()=>true));
            Require(r.Request(f.A,1,true));
            var path = Path.Combine(Directory.CreateDirectory(Path.Combine(root,name)).FullName,"sample.pending");
            File.WriteAllText(path,"仅用于隔离测试");
            await r.FlushAsync();
            Row("未决"+name,"排队后新增未决","False/0/仅用于隔离测试",$"{r.Active}/{r.Tx}/{File.ReadAllText(path)}",r);
        }
        var x = new Inputs(fade:2000);
        var outgoing = x.Catalog.Map(x.Light,x.Level,Flow.虚拟至实物);
        await using var lamp = await LinkageRun.StartAsync(x.Catalog,FleetMode.混合,new(folder.FullName,Fence,()=>true),[outgoing],Start);
        Require(lamp.Authorize(outgoing.Id,true) && lamp.Request(x.Dim,80));
        await lamp.FlushAsync();
        lamp.Advance(1000);
        lamp.Stop();
        lamp.Advance(1000);
        Row("过渡中停机","80%过半停止","40/0/0",$"{lamp.Simulated(x.Lamp.Output(Channel.亮度).Id).Number:0.####}/{lamp.Scheduled}/{lamp.Tx}",lamp);
        var data = f.Project.Data;
        var c = data.Configuration(f.A.Device)!;
        var revised = new CheckedProject(data with
        {
            Configurations = new([c with { Flags = [new("开关","开关","WriteFlag",false)] }])
        });
        var disabled = new Catalog(revised,f.Catalog.Virtual);
        Row("写标志失效","同设备同组但WriteFlag关闭","拒绝",Rejected(() => disabled.Map(f.Feedback,f.A,Flow.虚拟至实物)));
        var imported = new CheckedProject(data with
        {
            Configurations = null,
            Nodes = [..data.Nodes.Select(n => n.Id == f.A.Device ? n with { Model = "P" } : n)],
            Links = [new(f.A.Device,f.A.GroupId!.Value,new string('C',64),"","DI-A","GA-A","P","OI-1","O-1","APP","1","DEF","1.001",1)]
        });
        var importedCatalog = new Catalog(imported,f.Catalog.Virtual);
        Row("导入对象身份","M9静态关联","OI-1/False",$"{importedCatalog.Points.Single(x => x.Key.Physical).Key.Object}/{importedCatalog.Points.ContainsKey(f.A)}");
        var guard = new TransactionFence();
        using var lease = guard.Enter();
        string outcome;
        try
        {
            await using var wrong = await LinkageRun.StartAsync(f.Catalog,FleetMode.混合,new(folder.FullName,guard,()=>true));
            outcome = "放行";
        }
        catch (InvalidOperationException ex) { outcome = ex.Message; }
        Row("事务中启动","入口占用","诊断、管理或编程事务隔离",outcome);
    }
}
