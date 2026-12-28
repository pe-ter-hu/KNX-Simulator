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
    private static async Task VerifyParameters(MainWindow main,Action layout,Action<FrameworkElement,string> click)
    {
        var root=Directory.CreateTempSubdirectory();
        var workspace=new OfflineWorkspace(new SampleSource());
        var shell=new ShellViewModel(workspace,_=>true);
        var editor=workspace.Projects.Editor;
        string file=Path.Combine(root.FullName,"参数.knxwork"), package=Path.Combine(root.FullName,"对象.knxprod");
        editor.Create("实例验证");
        Guid Add(Kind kind,Guid parent=default,string dpt="")
        {
            var n=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,1,Dpt:dpt);
            editor.Apply(editor.Add(n),true);
            return n.Id;
        }
        var dev=Add(Kind.设备,Add(Kind.线路,Add(Kind.区域)));
        Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),"1.001");
        editor.Save(file);
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml()));
        var db=ProductLibrary.Open(root.FullName);
        db=db.Commit(db.PreviewImport(package),true);
        db=db.Commit(db.PreviewBind(editor.Current!,dev,db.Entries.Single()),true,editor.Current);
        editor.Close();
        main.DataContext=shell;
        var engineering=new EngineeringWindow(shell){Owner=main};
        var manager=shell.Manager;
        bool confirm=true;
        manager.Pick=_=>file;
        manager.Confirm=_=>confirm;
        async Task FileAction(string id)
        {
            click(engineering,id);
            await manager.Pending.WaitAsync(TimeSpan.FromSeconds(20));
            layout();
            Check(!manager.Status.Contains("失败"),manager.Status);
        }
        try
        {
            engineering.Show();
            layout();
            await FileAction("OpenFile");
            ((ListBox)engineering.FindName("ObjectList")).SelectedItem=manager.Rows.Single(r=>r.Id==dev);
            layout();
            Check(((Button)engineering.FindName("ConfigureDevice")).IsVisible,"参数入口");
            var vm=manager.Parameters(root.FullName);
            var window=new ParameterWindow(vm){Owner=engineering};
            vm.Pick=()=>package;
            vm.Confirm=_=>confirm;
            try
            {
                window.Show();
                layout();
                void Press(string id)=>click(window,id);
                async Task Wait()
                {
                    await vm.Pending.WaitAsync(TimeSpan.FromSeconds(20));
                    layout();
                    window.UpdateLayout();
                }
                Press("LoadPackage");
                await Wait();
                Check(vm.Pages.Length==2 && vm.Ready,vm.Status);
                var options=(ComboBox)window.FindName("Options");
                options.SelectedValue="0";
                layout();
                Press("SetParameter");
                Check(vm.Pages.Length==1 && !vm.Objects.Single().Enabled,vm.Status+" "+vm.Report);
                Press("Discard");
                Check(vm.Pages.Length==2 && vm.Objects.Single().Enabled,"取消后显隐");
                ((ComboBox)window.FindName("Pages")).SelectedIndex=1;
                layout();
                var input=(TextBox)window.FindName("RawValue");
                input.Text="128";
                Press("SetParameter");
                Check(vm.Status.Contains("范围"),vm.Status);
                input.Text="37";
                Press("SetParameter");
                Check(vm.Parameter?.Value=="37",vm.Report);
                Snapshot(window,"M11-Parameters");
                ((TabControl)window.FindName("ConfigTabs")).SelectedIndex=1;
                layout();
                ((ListBox)window.FindName("FlagRows")).SelectedItem=vm.Flags.Single(f=>f.Name=="ReadFlag");
                ((ComboBox)window.FindName("Groups")).SelectedIndex=0;
                layout();
                Press("FlagOff");
                Press("Link");
                Check(vm.Relations.Length==1,vm.Status+" "+vm.Report);
                Press("Unlink");
                Check(vm.Relations.Length==0,"解除");
                Press("Link");
                Snapshot(window,"M11-Objects");
                confirm=false;
                Press("CommitDraft");
                await Wait();
                Check(!editor.Dirty && vm.Status.Contains("未确认"),vm.Status);
                confirm=true;
                Press("CommitDraft");
                await Wait();
                Check(editor.NeedsUpgrade && editor.Dirty,vm.Status);
            }
            finally { vm.Confirm=_=>true; window.Close(); }
            confirm=false;
            await FileAction("SaveFile");
            Check(editor.Dirty && ProjectStore.Read(file).Data.Configurations==null,"拒绝升级");
            confirm=true;
            await FileAction("SaveFile");
            await FileAction("CloseFile");
            await FileAction("OpenFile");
            var stored=editor.Current!.Data.Configuration(dev)!;
            Check(stored.Parameters.Single().Raw=="37" && stored.Flags.Single() is {Flag:"ReadFlag",Enabled:false} &&
                stored.Associations.Length==1 && workspace.Tx==0,"重开参数、覆盖、关联和禁发");
            Console.WriteLine("通过  M11 实窗参数、显隐、越界、取消、标志、关联、升级及重开");
        }
        finally { engineering.Close(); await shell.CloseAsync(); root.Delete(true); }
    }
}
