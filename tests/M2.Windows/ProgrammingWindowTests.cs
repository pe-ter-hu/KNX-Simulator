using System.IO;
using System.Windows;
using System.Windows.Controls;
using Knx.Application;
using Knx.Desktop;
using Knx.Offline;
using Knx.Projects;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyProgramming(MainWindow main,Action layout,Action<FrameworkElement,string> click)
    {
        var root=Directory.CreateTempSubdirectory();
        var workspace=new OfflineWorkspace(new SampleSource());
        var shell=new ShellViewModel(workspace,_=>true);
        var editor=workspace.Projects.Editor;
        string file=Path.Combine(root.FullName,"目标.knxwork"), package=Path.Combine(root.FullName,"演练.knxprod");
        string report=Path.Combine(root.FullName,"报告.txt");
        editor.Create("照明演练");
        Guid Add(Kind kind,Guid parent=default,string dpt="")
        {
            var node=new Node(Guid.NewGuid(),kind,kind==Kind.设备?"门厅开关":kind.ToString(),parent,1,Dpt:dpt);
            editor.Apply(editor.Add(node),true);
            return node.Id;
        }
        var device=Add(Kind.设备,Add(Kind.线路,Add(Kind.区域)));
        var group=Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),"1.001");
        editor.Save(file);
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml()));
        var db=ProductLibrary.Open(root.FullName);
        db=db.Commit(db.PreviewImport(package),true);
        var snapshot=editor.Current!;
        db=db.Commit(db.PreviewBind(snapshot,device,db.Entries.Single()),true,snapshot);
        var draft=DeviceDraft.Open(snapshot,snapshot.Get(device),db,package)
            .Set("S","37").Associate("APP_O-1",snapshot.Get(group),true);
        editor.Apply(editor.Configure(draft),true);
        editor.Save(confirmUpgrade:true);
        byte[] original=File.ReadAllBytes(file);
        editor.Close();
        main.DataContext=shell;
        var parent=new EngineeringWindow(shell){Owner=main};
        try
        {
            parent.Show();
            shell.Manager.Pick=_=>file;
            click(parent,"OpenFile");
            await shell.Manager.Pending.WaitAsync(TimeSpan.FromSeconds(20));
            ((ListBox)parent.FindName("ObjectList")).SelectedItem=shell.Manager.Rows.Single(x=>x.Id==device);
            layout();
            Check(((Button)parent.FindName("ProgramDevice")).IsVisible,"设备编程入口");
            foreach (bool recovery in new[]{false,true})
            {
                var vm=shell.Programming(root.FullName,root.FullName);
                var window=new ProgrammingWindow(vm){Owner=parent};
                try
                {
                    window.Show();
                    vm.Pick=()=>package;
                    vm.Save=()=>report;
                    bool confirm=false;
                    vm.Confirm=text=>confirm && text.Contains("仅离线") && text.Contains("1.1.1");
                    var evidence=(TextBox)window.FindName("Evidence");
                    async Task Press(string name)
                    {
                        click(window,name);
                        await vm.Pending.WaitAsync(TimeSpan.FromSeconds(20));
                        layout();
                        window.UpdateLayout();
                    }
                    layout();
                    await Press("Preview");
                    if (!recovery)
                    {
                        Check(vm.Ready && evidence.Text.Contains("参数 S / L = 37") && evidence.Text.Contains("1/1/1"),vm.Status);
                        Snapshot(window,"M13-Plan");
                        await Press("Approve");
                        Check(!vm.Ready && !vm.Queued && vm.Status.Contains("未确认"),vm.Status);
                        confirm=true;
                        await Press("Preview");
                        await Press("Approve");
                        Check(vm.Queued && !vm.Ready && vm.Waiting.Length==1,vm.Status);
                        await Press("CancelQueue");
                        Check(!vm.Queued && vm.Waiting.Length==0,vm.Status);
                        await Press("Preview");
                        await Press("Approve");
                        await Press("StartQueue");
                        Check(vm.Percent==100 && evidence.Text.Contains("最终成功") && evidence.Text.Contains("回读验证"),vm.Report);
                        await Press("Export");
                        Check(File.ReadAllText(report).EndsWith(vm.Report,StringComparison.Ordinal),vm.Status);
                        ((ComboBox)window.FindName("Trial")).SelectedItem=ProgramTrial.确认后断线;
                        layout();
                        await Press("Preview");
                        await Press("Approve");
                        await Press("StartQueue");
                        Check(vm.Status.Contains("未决") && vm.Percent!=100 && evidence.Text.Contains("结果未知"),vm.Status);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-Pending");
                    }
                    else
                    {
                        Check(!vm.Queued && !vm.Ready && vm.Status.Contains("未决"),vm.Status);
                        confirm=true;
                        ((ComboBox)window.FindName("Scope")).SelectedItem=ProgramScope.只读恢复;
                        layout();
                        await Press("Preview");
                        await Press("Approve");
                        await Press("StartQueue");
                        Check(vm.Percent==100 && evidence.Text.Contains("只读恢复") && !evidence.Text.Contains("已发送"),vm.Report);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-Recovery");
                    }
                }
                finally { window.Close(); }
            }
            Check(!editor.Dirty && File.ReadAllBytes(file).SequenceEqual(original) && workspace.Tx==0,"正式工程不变、实发为零");
            Console.WriteLine("M13 WPF 预检、拒绝、队列取消、核验、导出、断线未决、重开只读恢复和零发送通过");
        }
        finally { parent.Close(); root.Delete(true); }
    }
}
