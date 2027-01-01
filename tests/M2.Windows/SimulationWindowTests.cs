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
        Console.WriteLine("M14 WPF 编辑、复制、删除、调光、色温、读取、故障、来源、工程变化、时钟、关闭、停用回归通过");
    }
}
