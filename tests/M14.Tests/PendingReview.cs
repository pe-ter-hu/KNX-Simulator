using Knx.Application;
using Knx.Desktop;
using Knx.Offline;
using Knx.Projects;
using Knx.ViewModels;

internal static partial class Program
{
    // 仅由隔离的 M13 测试夹具创建离线未决，模拟视图只取得只读上下文和事件入口。
    private static async Task PendingReview()
    {
        var root=Directory.CreateTempSubdirectory("m14-pending-");
        var workspace=new OfflineWorkspace(new SampleSource());
        var shell=new ShellViewModel(workspace,_=>true);
        try
        {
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
            queue.Authorize(Preview(ProgramScope.完整,ProgramTrial.确认后断线),true);
            var result=await queue.RunNextAsync();
            Check(result is {Pending:true,Stage:ProgramStage.等待人工恢复});
            (string Path,DateTime Time,string Data)[] Files() =>
                Directory.GetFiles(journal).Append(file).Order(StringComparer.Ordinal)
                    .Select(p=>(p,File.GetLastWriteTimeUtc(p),Convert.ToBase64String(File.ReadAllBytes(p)))).ToArray();
            var original=Files();
            Check(original.Length==6 && Directory.GetFiles(journal,"*.pending").Length==1);
            using var vm=new SimulationViewModel(shell.ReadContext,shell.Group.Events!,new(root.FullName));
            vm.Add.Execute(null);
            await FileAction(vm,vm.Save);
            vm.Start.Execute(null);
            Check(vm.Active);
            for (int i=0;i<100;i++)
            {
                vm.Input=(i%2).ToString();
                vm.Send.Execute(null);
            }
            vm.Stop.Execute(null);
            Test("M13 离线未决与工程六份原件，虚拟控制 100 次后内容和时间均不变",() =>
            {
                Check(shell.Group.Events!.Count==400 && shell.Bus.Events==null && workspace.Tx==0);
                Check(original.SequenceEqual(Files()) && !editor.Dirty && queue.Count==0);
                Check(Directory.GetFiles(journal,"*.verified").Length==0 && Directory.GetFiles(journal,"*.pending").Length==1);
            });
            Test("M13 仍拒绝新提交，仅允许只读恢复预览，无归档或重发",() =>
            {
                try { Preview(ProgramScope.完整); throw new Exception("未决未阻断新计划"); }
                catch(Exception ex) when ((ex is InvalidOperationException or InvalidDataException) && ex.Message.Contains("未决")) { }
                Preview(ProgramScope.只读恢复);
                Check(queue.Count==0 && original.SequenceEqual(Files()) && workspace.Tx==0);
            });
        }
        finally { shell.Close(); root.Delete(true); }
    }
}
