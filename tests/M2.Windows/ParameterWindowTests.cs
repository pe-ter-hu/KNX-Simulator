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
        var review = manager.Confirm;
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

            // 同一窗口、同一编辑器，直接从有配置的 v3 导入，不能用重开消除遗留状态。
            string ets = Path.Combine(root.FullName,"工程B.knxproj");
            string b = Path.Combine(root.FullName,"导入B.knxwork");
            string copy = Path.Combine(root.FullName,"副本B.knxwork");
            Fixture.ImportFile(ets);
            manager.Pick = verb => verb == "导入" ? ets : b;
            int prompts = 0;
            manager.Confirm = text =>
            {
                if (!text.StartsWith("升级 v2 → v3",StringComparison.Ordinal)) return true;
                prompts++;
                var inspect = engineering.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = engineering.OwnedWindows.OfType<Window>().Single(w=>w.IsVisible);
                    try
                    {
                        dialog.UpdateLayout();
                        var panel = (DockPanel)dialog.Content;
                        var preview = panel.Children.OfType<TextBox>().Single().Text;
                        Check(preview == text && preview.Contains(copy+".v2-archive"),preview);
                        Snapshot(dialog,confirm ? "M11-F01-Confirm" : "M11-F01-Cancel");
                        if (confirm)
                            panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                                .Single(btn=>Equals(btn.Content,"确认")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    finally { if (dialog.IsVisible) dialog.DialogResult=false; }
                },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                bool result = review(text);
                Check(inspect.Task.IsCompletedSuccessfully && result == confirm,"升级对话框");
                return result;
            };
            void Toolbar(System.Windows.Input.ICommand command)
            {
                var bar = (WrapPanel)((Button)engineering.FindName("SaveFile")).Parent;
                var button = bar.Children.OfType<Button>().Single(btn=>btn.Command == command);
                Check(button.IsVisible && button.IsEnabled,"工程工具栏");
                command.Execute(button.CommandParameter);
                layout();
            }
            void V2(string path)
            {
                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
                var envelope = json.RootElement;
                Check(envelope.GetProperty("Version").GetInt32()==2 &&
                    !envelope.GetProperty("Project").TryGetProperty("Configurations",out _) &&
                    ProjectStore.Read(path).Data.Links.Length==3 && prompts==0,"无配置 v2 和来源");
            }
            await FileAction("ImportFile");
            var imported = editor.Current!.Data;
            Check(imported.Configurations==null && editor.FileName==b,manager.Status);
            Toolbar(manager.Info);
            ((TextBox)engineering.FindName("NodeName")).Text="工程 B · 改名";
            click(engineering,"ApplyDraft");
            Check(editor.Dirty && !editor.NeedsUpgrade,manager.Status);
            await FileAction("SaveFile");
            V2(b);
            await FileAction("CloseFile");
            await FileAction("OpenFile");
            Check(editor.Current!.Data.Name=="工程 B · 改名" && editor.Current.Data.Id==imported.Id,"改名重开");
            Snapshot(engineering,"M11-F01-v2");
            manager.Pick = _=>copy;
            Toolbar(manager.SaveAs);
            await manager.Pending.WaitAsync(TimeSpan.FromSeconds(20));
            layout();
            V2(copy);
            Check(editor.Current!.Data.Id!=imported.Id && editor.FileName==copy,manager.Status);
            Console.WriteLine("通过  M11-F01 实窗 v3 直接导入、改名、保存重开及另存，均为 v2，未出现升级提示");

            ((ComboBox)engineering.FindName("TypePicker")).SelectedItem=Kind.设备;
            layout();
            click(engineering,"AddNode");
            ((TextBox)engineering.FindName("NodeName")).Text="新增设备";
            ((TextBox)engineering.FindName("LocalNumber")).Text="90";
            layout();
            click(engineering,"ApplyDraft");
            Check(manager.Selected?.Label.Contains("新增设备")==true,manager.Status);
            var id=manager.Selected!.Id;
            await FileAction("SaveFile");
            V2(copy);
            db=ProductLibrary.Open(root.FullName);
            db=db.Commit(db.PreviewBind(editor.Current!,id,db.Entries.Single()),true,editor.Current);
            var original=File.ReadAllBytes(copy);
            var receipt=ManualDeviceEvidence.FileName(editor.Current!.Data.Id);
            var proof=File.ReadAllBytes(receipt);
            var edit=manager.Parameters(root.FullName);
            var parameters=new ParameterWindow(edit){Owner=engineering};
            edit.Pick=()=>package;
            edit.Confirm=_=>true;
            try
            {
                parameters.Show();
                layout();
                click(parameters,"LoadPackage");
                await edit.Pending.WaitAsync(TimeSpan.FromSeconds(20));
                layout();
                Check(edit.Ready,edit.Status);
                ((ComboBox)parameters.FindName("Pages")).SelectedIndex=1;
                layout();
                ((TextBox)parameters.FindName("RawValue")).Text="42";
                click(parameters,"SetParameter");
                click(parameters,"CommitDraft");
                await edit.Pending.WaitAsync(TimeSpan.FromSeconds(20));
                layout();
                Check(editor.NeedsUpgrade && editor.Dirty,edit.Status);
            }
            finally { parameters.Close(); }
            confirm=false;
            await FileAction("SaveFile");
            Check(prompts==1 && editor.Dirty && File.ReadAllBytes(copy).SequenceEqual(original) &&
                File.ReadAllBytes(receipt).SequenceEqual(proof) && !Directory.Exists(copy+".v2-archive"),manager.Status);
            confirm=true;
            await FileAction("SaveFile");
            Check(prompts==2 && !editor.Dirty && File.ReadAllBytes(Path.Combine(copy+".v2-archive","original.knxwork"))
                .SequenceEqual(original),manager.Status);
            await FileAction("CloseFile");
            await FileAction("OpenFile");
            Check(editor.Current!.Data.Configuration(id)!.Parameters.Single().Raw=="42" &&
                editor.Current.Data.Links.SequenceEqual(imported.Links) && workspace.Tx==0,"升级重开和禁发");
            Snapshot(engineering,"M11-F01-v3");
            Console.WriteLine("通过  M11-F01 实窗首次实例配置、升级预览、取消、确认、原件保全及 v3 重开，发送 0");
        }
        finally { engineering.Close(); await shell.CloseAsync(); root.Delete(true); }
    }
}
