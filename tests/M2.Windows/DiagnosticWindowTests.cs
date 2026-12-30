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
    private static async Task VerifyDiagnostics(MainWindow main,Action layout,Action<FrameworkElement,string> click)
    {
        var root = Directory.CreateTempSubdirectory();
        var workspace = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(workspace,_=>true);
        var editor = workspace.Projects.Editor;
        string file = Path.Combine(root.FullName,"演练.knxwork");
        editor.Create("培训线路");
        Guid id = default;
        foreach(var kind in new[]{Kind.区域,Kind.线路,Kind.设备})
        {
            var n = new Node(Guid.NewGuid(),kind,kind.ToString(),id,1);
            editor.Apply(editor.Add(n),true);
            id = n.Id;
        }
        editor.Save(file);
        editor.Close();
        main.DataContext = shell;
        var parent = new EngineeringWindow(shell) { Owner=main };
        try
        {
            parent.Show();
            shell.Manager.Pick = _=>file;
            click(parent,"OpenFile");
            await shell.Manager.Pending.WaitAsync(TimeSpan.FromSeconds(10));
            ((ListBox)parent.FindName("ObjectList")).SelectedItem=shell.Manager.Rows.Single(x=>x.Id==id);
            layout();
            Check(((Button)parent.FindName("DiagnoseDevice")).IsVisible,"诊断入口");
            var model = shell.Diagnostics(root.FullName,root.FullName);
            var window = new DiagnosticWindow(model){Owner=parent};
            try
            {
                window.Show();
                layout();
                model.Confirm = text => text.Contains("本机模拟") && text.Contains("1.1.1");
                ((TextBox)window.FindName("SerialInput")).SetCurrentValue(TextBox.TextProperty,"SIM-01");
                ((TextBox)window.FindName("NextAddress")).SetCurrentValue(TextBox.TextProperty,"1.1.2");
                foreach(string action in new[]{"Scan","Identify","Write"})
                {
                    ((CheckBox)window.FindName("Authorize")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
                    layout();
                    Check(model.Authorized && model.Serial=="SIM-01" && model.NewAddress=="1.1.2","输入绑定");
                    click(window,action);
                    await model.Pending.WaitAsync(TimeSpan.FromSeconds(10));
                    layout();
                    Check(!model.Authorized && model.Percent==100,model.Status);
                }
                var report = ((TextBox)window.FindName("Evidence")).Text;
                Check(report.Contains("回读确认成功") && report.Contains("模拟写入 1") &&
                    editor.Current!.Get(id).Number==1 && !editor.Dirty && workspace.Tx==0,"模拟回读与工程隔离");
                var export = (Button)window.FindName("ExportReport");
                var surface = (FrameworkElement)window.Content;
                var bottom = export.TranslatePoint(new Point(0,export.ActualHeight),surface).Y;
                Check(bottom <= surface.ActualHeight && model.Status.StartsWith("回读确认成功"),"窗口底栏及状态");
                Snapshot(window,"M12-diagnostics");
                Check(((Button)window.FindName("InspectWire")).IsVisible,"离线核验入口");
                var inspect=new InspectionWindow(model.Inspection){Owner=window};
                try
                {
                    inspect.Show();
                    layout();
                    var vm=(InspectionViewModel)inspect.DataContext;
                    ((TextBox)inspect.FindName("LocalAddressInput")).SetCurrentValue(TextBox.TextProperty,"1.1.254");
                    ((TextBox)inspect.FindName("Packets")).SetCurrentValue(TextBox.TextProperty,"2900B060110111FE0303400701");
                    layout();
                    click(inspect,"Inspect");
                    layout();
                    var evidence=((TextBox)inspect.FindName("InspectionReport")).Text;
                    Check(evidence.Contains("DD0 0701") && evidence.Contains("离线报文核验") &&
                        evidence.Contains("1100B06000001101010300") && vm.Formats.Count==4,"离线协议核验与请求预览 "+evidence);
                    var target=Path.Combine(root.FullName,"离线报告.txt");
                    vm.Pick=()=>target;
                    click(inspect,"ExportInspection");
                    layout();
                    Check(File.ReadAllText(target).Contains("DD0 0701") && !editor.Dirty && workspace.Tx==0,"离线导出");
                    Snapshot(inspect,"M12-wire");
                    var formats=(ComboBox)inspect.FindName("PacketFormat");
                    var packets=(TextBox)inspect.FindName("Packets");
                    const string response="2900B060110111FE0303400701";
                    foreach(var (index,raw) in new[]{(1,"0113150008000D01030000"+response+new string('0',80)),
                        (2,"06100420001704000000"+response),(3,"061005300013"+response)})
                    {
                        formats.SelectedIndex=index;
                        packets.SetCurrentValue(TextBox.TextProperty,raw);
                        layout();
                        Check(vm.Report=="" && !vm.Export.CanExecute(null),"切换格式清除旧证据");
                        click(inspect,"Inspect");
                        layout();
                        Check(vm.Report.Contains("DD0 0701") && vm.Report.Contains(raw) &&
                            vm.Report.Contains("请求预览")== (index!=3),"实窗格式 "+index+" "+vm.Report);
                    }
                    formats.SelectedIndex=0;
                    ((ComboBox)inspect.FindName("InspectionTaskChoice")).SelectedItem=InspectionTask.编号连接设备信息;
                    ((TextBox)inspect.FindName("ObjectIndexInput")).SetCurrentValue(TextBox.TextProperty,"2");
                    packets.SetCurrentValue(TextBox.TextProperty,
                        ">1100B060000011010080\n>1100B060000011010543D5000B1001\n2900B060110111FE00C2\n"+
                        "2900B060110111FE0B43D6000B1001AABBCC112233\n>1100B0600000110100C2\n>1100B060000011010081");
                    layout();
                    click(inspect,"Inspect");
                    layout();
                    Check(vm.Report.Contains("序列号 AABBCC112233") && vm.Report.Contains("完整编号记录") &&
                        !editor.Dirty && workspace.Tx==0,"实窗编号连接 "+vm.Status+vm.Report);
                    Snapshot(inspect,"M12-connection");
                    Console.WriteLine("通过  M12 WPF 离线报文、四种格式、DD0 预览、编号连接、报告导出和工程零变更");
                }
                finally {inspect.Close();}
                Check(model.ManualAddress=="","模拟地址不填入工程");
                ((TextBox)window.FindName("LocalInput")).SetCurrentValue(TextBox.TextProperty,"1.1.3");
                model.ConfirmLocal=_=>false;
                click(window,"LocalChange");
                Check(!editor.Dirty && editor.Current!.Get(id).Number==1,"拒绝工程修改");
                model.ConfirmLocal=text=>text.Contains("仅修改本地工程") && text.Contains("1.1.1 → 1.1.3");
                click(window,"LocalChange");
                Check(editor.Dirty && editor.Current!.Get(id).Number==3 && workspace.Tx==0,"独立确认工程地址");
                editor.Apply(editor.Undo(),true);
                Check(editor.Current!.Get(id).Number==1 && workspace.Tx==0,"工程撤销不反写");
                Console.WriteLine("通过  M12 独立手工地址预览、拒绝、确认及撤销零发送");
                Console.WriteLine("通过  M12 WPF 工程入口、模拟扫描、编程识别、单次写入回读、工程隔离与零实发");
            }
            finally { window.Close(); }
        }
        finally
        {
            // 撤销也产生新修订。清理本用例的临时工程，避免主窗退出时弹出未保存确认。
            editor.Close(discard:true);
            parent.Close();
            root.Delete(true);
        }
    }
}
