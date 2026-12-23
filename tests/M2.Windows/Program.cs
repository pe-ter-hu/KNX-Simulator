using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Knx.Desktop;
using Knx.ViewModels;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // 使用真实入口、应用资源、窗口和 Dispatcher。只选 L，不触发模态确认。
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.Dispatcher.InvokeAsync(() =>
        {
            int code = 1;
            try
            {
                Verify((MainWindow)app.MainWindow);
                Console.WriteLine("通过  WPF 窗口、页签、双表、冻结选择、列绑定和会话结束");
                code = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { app.Shutdown(code); }
        }, DispatcherPriority.ApplicationIdle);
        return app.Run();
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    private static void Verify(MainWindow window)
    {
        void Layout()
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            window.UpdateLayout();
        }
        void Click(FrameworkElement owner, string name)
        {
            var button = (Button)owner.FindName(name);
            Check(button.IsVisible && button.IsEnabled && button.Command != null, name);
            button.Command!.Execute(button.CommandParameter);
            Layout();
        }
        var vm = (ShellViewModel)window.DataContext;
        var tabs = (TabControl)window.FindName("Tabs");
        var group = (MonitorView)window.FindName("GroupPage");
        var bus = (MonitorView)window.FindName("BusPage");
        var g = (DataGrid)group.FindName("Records");
        var b = (DataGrid)bus.FindName("Records");
        Check(window.IsVisible && group.IsVisible && !bus.IsVisible, "启动页");
        Check(g.Columns.Count == 13 && b.Columns.Count == 11, "列生成");
        Click(window, "LoadButton");
        Click(group, "RecordButton");
        tabs.SelectedIndex = 1;
        Layout();
        Check(bus.IsVisible && !group.IsVisible && !vm.Exclusive, "切换页签");
        Click(bus, "RecordButton");
        tabs.SelectedIndex = 0;
        Layout();
        for (int i = 0; i < 3; i++) Click(window, "StepButton");
        Check(g.Items.Count == 3 && b.Items.Count == 3, "两页数据绑定");
        g.SelectedIndex = 1;
        Layout();
        Click(group, "PauseButton");
        Click(window, "FillButton");
        Check(g.Items.Count == 3 && vm.Group.Count == 12 && b.Items.Count == 16, "暂停显示继续追加");
        Click(group, "PauseButton");
        Check(g.Items.Count == 12 && g.SelectedIndex == 1 && vm.Group.Selected?.Sequence == 2, "恢复选择");
        Check(g.ItemContainerGenerator.ContainerFromIndex(1) is DataGridRow, "生成可见行");
        vm.Group.Columns[0].Shown = false;
        Layout();
        Check(g.Columns[0].Visibility == Visibility.Collapsed && b.Columns[0].Visibility == Visibility.Visible, "独立列");
        vm.Group.ShowAll.Execute(null);
        Layout();
        Check(g.Columns[0].Visibility == Visibility.Visible, "列恢复");
        vm.End.Execute(null);
        Layout();
        Check(!vm.Step.CanExecute(null) && g.Items.Count == 12, "结束会话保留记录");
        window.Close();
    }
}
