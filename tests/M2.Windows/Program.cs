using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Knx.Application;
using Knx.Offline;
using System.Windows.Controls;
using System.Windows.Threading;
using Knx.Desktop;
using Knx.ViewModels;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // 使用真实入口、应用资源、窗口和 Dispatcher。切换测试用确认回调，不触发模态弹窗。
        var app = new App();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            e.Handled = true;
            app.Shutdown(1);
        };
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
        Check(window.DataContext is ShellViewModel, "启动装配");
        // 托管桌面可能小于目标窗口，前两张按宽布局，最后一张按窄布局。
        window.MinWidth = 1560;
        window.Width = 1560;
        window.Height = 850;
        var vm = new ShellViewModel(new OfflineWorkspace(new SampleSource()), _ => true);
        window.DataContext = vm;
        Layout();
        var tabs = (TabControl)window.FindName("Tabs");
        var group = (MonitorView)window.FindName("GroupPage");
        var bus = (MonitorView)window.FindName("BusPage");
        var g = (DataGrid)group.FindName("Records");
        var b = (DataGrid)bus.FindName("Records");
        Check(window.IsVisible && group.IsVisible && !bus.IsVisible, "启动页");
        Check(g.Columns.Count == 13 && b.Columns.Count == 11, "列生成");
        Click(window, "LoadButton");
        Click(group, "RecordButton");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
        Layout();
        Check(bus.IsVisible && !group.IsVisible && !vm.Exclusive, "切换页签");
        Click(bus, "RecordButton");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 0);
        Layout();
        for (int i = 0; i < 3; i++) Click(window, "StepButton");
        Check(g.Items.Count == 3 && b.Items.Count == 3, "两页数据绑定");
        g.SelectedIndex = 1;
        Layout();
        Check(vm.Group.Selected?.Sequence == 2, "用户选择回写");
        Click(group, "PauseButton");
        Click(window, "FillButton");
        Check(g.Items.Count == 3 && vm.Group.Count == 12 && b.Items.Count == 16, "暂停显示继续追加");
        Click(group, "PauseButton");
        Console.WriteLine($"恢复后行数 {g.Items.Count}，选中下标 {g.SelectedIndex}，捕获序号 {vm.Group.Selected?.Sequence}");
        Check(g.Items.Count == 12 && g.SelectedIndex == 1 && vm.Group.Selected?.Sequence == 2, "恢复选择");
        Check(g.ItemContainerGenerator.ContainerFromIndex(1) is DataGridRow, "生成可见行");
        vm.Group.Columns[0].Shown = false;
        Layout();
        Check(g.Columns[0].Visibility == Visibility.Collapsed && b.Columns[0].Visibility == Visibility.Visible, "独立列");
        vm.Group.ShowAll.Execute(null);
        Layout();
        Check(g.Columns[0].Visibility == Visibility.Visible, "列恢复");
        g.SelectedIndex = 4;
        Layout();
        Check(vm.Group.Selected?.Value == "100%", "L05 解释值");
        Snapshot(window, "L05");
        vm.ActiveTab = 1;
        Layout();
        b.SelectedIndex = 14;
        b.ScrollIntoView(b.Items[14]);
        Layout();
        Check(bus.IsVisible && vm.Bus.Selected?.Repeat == "否（受限）", "L15 受限字段");
        Snapshot(window, "L15");
        vm.ActiveTab = 0;
        Layout();
        Check(g.SelectedIndex == 4 && b.SelectedIndex == 14, "切页保留选择");
        var address = (TextBox)group.FindName("AddressFilter");
        address.SetCurrentValue(TextBox.TextProperty, "1/2/3");
        Layout();
        Check(g.Items.Count == 6 && b.Items.Count == 16 && vm.Group.Selected == null, "地址筛选与选择清空");
        vm.Group.Reset.Execute(null);
        Layout();
        Check(g.Items.Count == 12 && address.Text == "", "清除筛选");
        vm.End.Execute(null);
        Layout();
        Check(!vm.Step.CanExecute(null) && g.Items.Count == 12, "结束会话保留记录");
        vm.SourceIndex = 1;
        Click(window, "LoadButton");
        Check(vm.Exclusive && bus.IsVisible && !vm.Group.Record.CanExecute(null), "R 模拟独占");
        Click(bus, "RecordButton");
        Click(window, "FillButton");
        b.SelectedIndex = 2;
        window.MinWidth = 960;
        window.Width = 1024;
        window.Height = 680;
        Layout();
        Check(b.Items.Count == 4 && g.Items.Count == 0 && vm.Bus.Selected?.Reason == "校验错误", "R03 诊断");
        Snapshot(window, "R03");
        window.Close();
    }

    // 仅渲染本程序的合成样例区，不采集桌面、其他窗口或系统通知。
    private static void Snapshot(MainWindow window, string id)
    {
        var view = (FrameworkElement)window.Content;
        int width = (int)Math.Ceiling(view.ActualWidth);
        int height = (int)Math.Ceiling(view.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = Directory.CreateDirectory(Path.Combine("artifacts", "m2")).FullName;
        using var file = File.Create(Path.Combine(path, id + ".png"));
        encoder.Save(file);
        Console.WriteLine($"{id} 视图渲染 {width} × {height}");
    }
}
