using Knx.Application;
using Knx.Linkage;
using Knx.Offline;
using Knx.Projects;
using Knx.Simulation;

internal static partial class Program
{
    // 仅在临时目录中由原 M13 演练入口生成未决，M15 只检查目录，不持有事务对象。
    private static async Task Journal()
    {
        var root = Root;
        var workspace = new OfflineWorkspace(new SampleSource());
        var package=Path.Combine(root.FullName,"test.knxprod");
        var products=Path.Combine(root.FullName,"products");
        var file=Path.Combine(root.FullName,"test.knxwork");
        var journal=Path.Combine(root.FullName,"Programming-Sim");
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml().ReplaceLineEndings("\n")));
        var editor=workspace.Projects.Editor;
        editor.Create("未决保护");
        Guid Add(Kind kind, Guid parent=default, string dpt="")
        {
            var n=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,1,Dpt:dpt);
            editor.Apply(editor.Add(n),true);
            return n.Id;
        }
        var id=Add(Kind.设备,Add(Kind.线路,Add(Kind.区域)));
        var group=Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),"1.001");
        editor.Save(file);
        var db=ProductLibrary.Open(products);
        db=db.Commit(db.PreviewImport(package),true);
        var project=editor.Current!;
        db=db.Commit(db.PreviewBind(project,id,db.Entries.Single()),true,project);
        var draft=DeviceDraft.Open(project,project.Get(id),db,package).Set("S","42").Associate("APP_O-1",project.Get(group),true);
        editor.Apply(editor.Configure(draft),true);
        editor.Save(confirmUpgrade:true);
        using var queue=new ProgrammingQueue(workspace,products,root.FullName,()=>true);
        ProgrammingPlan Preview(ProgramScope scope,ProgramTrial trial=ProgramTrial.正常) =>
            queue.Preview(id,package,[queue.Fixture(id)],scope,trial);
        var catalog = new Catalog(editor.Current,Configuration.Empty);
        var a = catalog.Points.Keys.Single();
        await using var run = await LinkageRun.StartAsync(catalog,FleetMode.实物,new(root.FullName,Fence,()=>true));
        Require(run.Request(a,1,true));
        using (Fence.Enter())
        {
            queue.Authorize(Preview(ProgramScope.完整,ProgramTrial.确认后断线),true);
            await run.FlushAsync();
            Row("编程排队","M13授权，M15已排队","1/0/0/False",$"{queue.Count}/{run.Tx}/{run.Pending}/{run.Active}",run);
            var result = await queue.RunNextAsync();
            Require(result.Pending && result.Stage == ProgramStage.等待人工恢复);
        }
        (string Path,DateTime Time,string Data)[] Files() =>
            Directory.GetFiles(journal).Append(file).Order(StringComparer.Ordinal)
                .Select(p => (p,File.GetLastWriteTimeUtc(p),Convert.ToBase64String(File.ReadAllBytes(p)))).ToArray();
        var before = Files();
        string resultText;
        try
        {
            await using var denied = await Run(new Inputs());
            resultText = "误放行";
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("未决")) { resultText = "拒绝"; }
        Row("未决隔离","M13真实离线未决","拒绝/1/0",$"{resultText}/{Directory.GetFiles(journal,"*.pending").Length}/{queue.Count}");
        using (Fence.Enter()) Preview(ProgramScope.只读恢复);
        Row("只读恢复","原六件字节和时间","6/True/0",$"{before.Length}/{before.SequenceEqual(Files())}/{workspace.Tx}");
    }
}
