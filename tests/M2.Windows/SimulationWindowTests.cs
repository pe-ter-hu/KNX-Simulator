using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Knx.Application;
using Knx.Desktop;
using Knx.Events;
using Knx.Offline;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifySimulation(MainWindow main, Action layout, Action<FrameworkElement,string> click)
    {
        var workspace = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(workspace, _ => true);
        main.DataContext = shell;
        layout();
        var group = (MonitorView)main.FindName("GroupPage");
        var bus = (MonitorView)main.FindName("BusPage");
        var panel = (Expander)group.FindName("BusinessPanel");
        Check(!panel.IsVisible && shell.Bus.Events == null, "未启动扩展不显示事件");
        var button = (Button)main.FindName("SimulationButton");
        Check(button.IsVisible && button.IsEnabled, "模拟入口");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        layout();
        var window = main.OwnedWindows.OfType<SimulationWindow>().Single();
        var vm = (SimulationViewModel)window.DataContext;
        vm.Confirm = _ => true;
        window.MinWidth = window.Width = 1220;
        window.MinHeight = window.Height = 760;
        layout();
        void Press(string name) => click(window,name);
        void Text(string name, string text)
        {
            var box = window.FindName(name) as TextBox ?? throw new InvalidOperationException($"找不到输入框 {name}。");
            Check(box.IsVisible && box.IsEnabled, name);
            box.SetCurrentValue(TextBox.TextProperty,text);
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            layout();
        }
        try
        {
            ((ComboBox)window.FindName("KindPicker")).SetCurrentValue(Selector.SelectedItemProperty,DeviceKind.RGB);
            layout();
            Press("AddDevice");
            Check(vm.Selected?.Kind == DeviceKind.RGB && vm.Devices.Count == 1,vm.Status);
            Press("EditDevice");
            Text("DeviceName","会议室彩灯");
            Text("FadeMs","2000");
            var grid = (DataGrid)window.FindName("PortEditor");
            Check(grid.IsVisible && grid.Items.Count == 9, "RGB 对象");
            ((PortDraft)grid.Items[2]).Group = "1/1/1";
            ((PortDraft)grid.Items[3]).Group = "1/1/2";
            grid.Items.Refresh();
            layout();
            Snapshot(window,"M14-Objects");
            Press("ApplyDevice");
            Check(vm.Selected is { Name: "会议室彩灯", FadeMs: 2000 } && vm.Selected.Ports[2].Group == "1/1/1",vm.Status);
            Press("CopyDevice"); Check(vm.Devices.Count == 2 && vm.Selected?.Ports[2].Group == "",vm.Status);
            Press("DeleteDevice"); Check(vm.Devices.Count == 1,vm.Status);
            Press("StartSimulation");
            var ports = (DataGrid)window.FindName("PointList");
            ports.SelectedIndex = 2; layout(); Text("CommandValue","80"); Press("WriteGroup");
            Press("PauseSimulation");
            Check(vm.Paused && !((Button)window.FindName("AdvanceClock")).IsEnabled,vm.Status);
            Press("ResumeSimulation"); Press("AdvanceClock");
            Check(vm.Summary.Contains("亮度  40"),vm.Summary);
            ports.SelectedIndex = 5; layout(); Text("CommandValue","3200"); Press("SubmitValue");
            Text("Milliseconds","2000"); Press("AdvanceClock");
            Check(vm.Summary.Contains("亮度  80") && vm.Summary.Contains("色温  3200"),vm.Summary);
            ports.SelectedIndex = 3; layout(); Press("ReadBack");
            Snapshot(window,"M14-Light");
            Check(panel.IsVisible, "群组页事件入口");
            panel.IsExpanded = true;
            layout();
            var table = (DataGrid)group.FindName("BusinessRows");
            Check(table.IsVisible && table.Items.Count > 0 && table.Items[0] is BusinessEvent
                { Kind: EventKind.读取响应, Source: EventSource.虚拟设备, Value.Number: 80, Group: "1/1/2", Capture: null },vm.Status);
            table.SelectedIndex = 0; layout();
            Check(table.ItemContainerGenerator.ContainerFromIndex(0) is DataGridRow, "模拟行可见");
            Snapshot(main,"M14-Group");
            Check(!((Expander)bus.FindName("BusinessPanel")).IsVisible &&
                workspace.Bus.Count == 0 && workspace.Group.Count == 0 && workspace.Tx == 0, "双页与实发隔离");

            // 用窗口控件提交两个独立请求，检查第二次的中间反馈和第一次的到期反馈。
            Press("StopSimulation"); Press("StartSimulation");
            Text("Milliseconds","1000");
            var page = shell.Group.Events!;
            void Repeat(int index, string input, decimal middle, decimal target, string image)
            {
                ports.SelectedIndex = index;
                layout();
                Text("CommandValue",input);
                string command = index == 2 ? "WriteGroup" : "SubmitValue";
                Press(command);
                var original = page.Rows.First(e=>e.Kind==EventKind.控制请求);
                Check(original.ObjectNumber==index && original.Source==EventSource.虚拟设备,vm.Status);
                Press("AdvanceClock");
                Press(command);
                var repeat = page.Rows.First(e=>e.Kind==EventKind.处理结果);
                int output = index == 0 ? 3 : index + 1;
                var sample = page.Rows.First(e=>e.Kind==EventKind.模拟反馈 && e.ObjectNumber==output);
                Check(repeat.Quality==Quality.重复 && repeat.Correlation!=original.Correlation &&
                    sample.Correlation==repeat.Correlation && sample.Quality==Quality.过渡中 &&
                    sample.Value?.Number==middle && sample.ElapsedMs==original.ElapsedMs+1000,vm.Summary);
                Press("AdvanceClock");
                var final = page.Rows.First(e=>e.Kind==EventKind.模拟反馈 && e.ObjectNumber==output);
                Check(final.Correlation==original.Correlation && final.Quality==Quality.正常 &&
                    final.Value?.Number==target && final.ElapsedMs==original.ElapsedMs+2000 &&
                    final.Capture==null && page.Rejected==0 && vm.Clock.Contains("取消 0"),vm.Summary);
                if (output==3)
                    Check(page.Rows.First(e=>e.Kind==EventKind.模拟反馈 && e.ObjectNumber==1)
                        .Value?.Number==(target==0 ? 0 : 1),vm.Summary);
                Snapshot(window,"M14-Repeat"+image);
            }
            Repeat(0,"1",50,100,"On");
            Repeat(2,"80",90,80,"Level");
            Repeat(5,"3200",3600,3200,"Kelvin");
            Repeat(7,"#FF0000",0xff8080,0xff0000,"Color");
            Repeat(0,"0",40,0,"Off");
            Text("CommandValue","1"); Press("SubmitValue");
            Press("AdvanceClock"); Press("AdvanceClock");
            Check(vm.Summary.Contains("亮度  80") && vm.Summary.Contains("色温  3200") &&
                vm.Summary.Contains("#FF0000") && workspace.Tx==0 && workspace.Group.Count==0 &&
                workspace.Bus.Count==0 && shell.Bus.Events==null,vm.Summary);
            Console.WriteLine("M14-F06 WPF 重复开关和亮度、色温、RGB 原截止点 5/5，恢复亮度 80，取消 0，TX 0");
            ports.SelectedIndex = 3; layout();
            ((ComboBox)window.FindName("FaultPicker")).SetCurrentValue(Selector.SelectedItemProperty,Failure.离线);
            layout(); Press("ChangeFault"); Press("ReadBack");
            Check(shell.Group.Events!.Rows[0].Quality == Quality.离线,vm.Status);
            Press("StopSimulation"); Press("StartSimulation");
            ports.SelectedIndex = 2; layout(); Text("CommandValue","75"); Press("SubmitValue");
            int count = shell.Group.Events.Count;
            workspace.Projects.Editor.Create("工程变化");
            vm.Pulse(); layout();
            Check(!vm.Active && vm.Status.Contains("工程变化") && shell.Group.Events.Count == count,vm.Status);
            workspace.Projects.Editor.Close(true);
            Press("StartSimulation");
            Press("EditDevice"); Check(!vm.Active && vm.Editing,"运行期修改先停用");
            Press("CancelEdit");
            Press("StartSimulation");
            vm.Manual = false;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (vm.Clock.Contains("+0 ms")) await Task.Delay(30,limit.Token);
            Check(vm.Running,vm.Status);
        }
        finally { window.Close(); layout(); }
        Check(!vm.Active && !main.OwnedWindows.OfType<SimulationWindow>().Any(), "窗口退出释放");
        int before = shell.Group.Events!.Count;
        await Task.Delay(250); layout();
        Check(shell.Group.Events.Count == before && workspace.Tx == 0 && workspace.Bus.Count == 0,"关闭后无迟到事件");
        click(main,"LoadButton"); click(group,"RecordButton"); click(main,"StepButton");
        Check(workspace.Group.Count == 1 && shell.Group.Events.Count == before, "停用后核心可独立收报");
        await VerifySimulationFiles(main, shell, layout, click);
        await VerifyRevisionControls(main, layout, click);
        Console.WriteLine("M14 WPF 编辑、复制、删除、调光、色温、读取、故障、来源、工程变化、时钟、关闭、停用回归通过");
    }

    // 文件控件测试另用临时根，不能覆盖桌面用户的实际配置。
    private static async Task VerifySimulationFiles(MainWindow main, ShellViewModel shell,
        Action layout, Action<FrameworkElement,string> click)
    {
        var temp = Directory.CreateTempSubdirectory("m14-window-");
        var model = new SimulationViewModel(shell.ReadContext, shell.Group.Events!, new(temp.FullName));
        var dialog = new SimulationWindow(model) { Owner = main };
        model.Confirm = _ => true;
        async Task FileCommand(string name)
        {
            click(dialog, name);
            await model.Pending.WaitAsync(TimeSpan.FromSeconds(15));
            layout();
            Check(model.Ready, model.Status);
        }
        try
        {
            dialog.Show();
            layout();
            click(dialog, "AddDevice");
            var original = model.Selected!;
            await FileCommand("SaveConfig");
            var path = Path.Combine(temp.FullName, "VirtualDevices", "devices.knxsim");
            Check(File.Exists(path), model.Status);
            click(dialog, "EditDevice");
            var enable = (CheckBox)dialog.FindName("EnableDevice");
            enable.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            enable.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
            click(dialog, "ApplyDevice");
            Check(model.Selected?.Enabled == false && !((Button)dialog.FindName("StartSimulation")).IsEnabled, model.Status);
            await FileCommand("SaveConfig");
            click(dialog, "DeleteDevice");
            Check(model.Devices.Count == 0, model.Status);
            await FileCommand("OpenConfig");
            Check(model.Selected?.Id == original.Id && !model.Selected.Enabled, model.Status);
            File.WriteAllText(path, "{");
            await FileCommand("OpenConfig");
            Check(model.Status.Contains("文件操作失败") && model.Selected?.Id == original.Id, model.Status);
            await FileCommand("RecoverConfig");
            Check(model.Selected?.Enabled == true && model.Selected.Ports[0].Id == original.Ports[0].Id, model.Status);
            click(dialog, "StartSimulation");
            Check(model.Active && !((Button)dialog.FindName("SaveConfig")).IsEnabled, model.Status);
            click(dialog, "DeleteDevice");
            Check(!model.Active && model.Devices.Count == 0 && shell.Group.Count == 1, model.Status);
            Console.WriteLine("M14 WPF 临时根保存、停用、重开、损坏保留、备份读取、运行中删除通过");
        }
        finally
        {
            dialog.Close();
            if (model.Pending.IsCompleted) temp.Delete(true);
        }
    }
}
