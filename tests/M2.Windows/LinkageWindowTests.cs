using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Knx.Application;
using Knx.Desktop;
using Knx.Linkage;
using Knx.Offline;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyLinkage(MainWindow main,Action layout,Action<FrameworkElement,string> click)
    {
        var workspace = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(workspace,_ => true);
        main.DataContext = shell;
        layout();
        var button = (Button)main.FindName("LinkageButton");
        Check(button.IsVisible && button.IsEnabled,"M15 主入口");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        layout();
        main.OwnedWindows.OfType<LinkageWindow>().Single().Close();
        var root = Directory.CreateTempSubdirectory("m15-window-");
        var inputs = new Inputs();
        var config = new ConfigurationStore(root.FullName);
        config.Save(inputs.Catalog.Virtual,inputs.Catalog.View);
        var model = new LinkageViewModel(() => new(inputs.Project,() => true,null,null),shell.Group,root.FullName);
        var window = new LinkageWindow(model) { Owner = main, MinWidth = 1320, MinHeight = 850 };
        window.Show();
        model.Confirm = _ => true;
        layout();
        async Task Press(string name)
        {
            click(window,name);
            await model.Work;
            layout();
        }
        var fleet = (ComboBox)window.FindName("Fleet");
        var points = (DataGrid)window.FindName("PointsGrid");
        void Select(Endpoint key)
        {
            points.SelectedItem = model.Rows.Single(x => x.Point.Key == key);
            layout();
            Check(model.Selected?.Point.Key == key,"M15 目标选择");
        }
        try
        {
            await Press("LoadCatalog");
            Check(model.Devices.Length == 4 && points.Items.Count == model.Points.Length,model.Status);
            await Press("RunStart");
            Select(inputs.Level);
            await Press("WritePoint");
            Check(model.Run is { Active:true,Calls:0,Tx:0,Denied:1 },model.Status);
            Snapshot(window,"M15-Pure");
            fleet.SelectedItem = FleetMode.混合;
            layout();
            Check(!model.Active,"模式切换未停止");
            model.From = model.Points.Single(x => x.Key == inputs.Feedback);
            model.To = model.Points.Single(x => x.Key == inputs.A);
            model.Direction = Flow.虚拟至实物;
            await Press("AddDirection");
            Check(model.Maps.Length == 1,model.Status);
            await Press("SaveMaps");
            await Press("RunStart");
            ((ListBox)window.FindName("Routes")).SelectedIndex = 0;
            await Press("Grant");
            var run = model.Run!;
            Check(run.Allowed(model.Maps[0].Id),model.Status);
            Select(inputs.Power);
            await Press("WritePoint");
            Check(run.Tx == 1 && run.State(inputs.A).Actual == null,model.Status);
            Snapshot(window,"M15-Authorized");
            await Press("Revoke");
            Check(!run.Allowed(model.Maps[0].Id),model.Status);
            Select(inputs.Level);
            ((TextBox)window.FindName("TargetValue")).Text = "80";
            await Press("WritePoint");
            ((TextBox)window.FindName("InputHex")).Text = "2900BCE01101090202008066";
            await Press("InputFrame");
            var s = run.State(inputs.Level);
            Check(s is { Target.Value.Number:80, Actual:null, Fixture.Value.Number:40,Different:true } && run.Tx == 2,
                "M15 命令反馈分离 " + model.Status);
            ((TabControl)window.FindName("Details")).SelectedIndex = 1;
            layout();
            ((ListBox)window.FindName("Log")).SelectedIndex = 0;
            layout();
            Snapshot(window,"M15-Feedback");
            var group = (MonitorView)main.FindName("GroupPage");
            var panel = (Expander)group.FindName("LinkPanel");
            panel.IsExpanded = true;
            layout();
            Check(panel.IsVisible && shell.Group.LinkRows.Any(x => x.Contains("隔离替身")) &&
                shell.Group.LinkRows.Any(x => x.Contains("虚拟设备")) && shell.Bus.LinkRows.Length == 0 &&
                workspace.Bus.Count == 0 && workspace.Tx == 0,"M15 群组与真实捕获隔离");
            Snapshot(main,"M15-Group");
            using (LinkageViewModel.Transactions.Enter()) { model.Pulse(); await model.Work; }
            Check(!run.Active && run.Pending == 0 && !run.Allowed(model.Maps[0].Id),"事务开始应隔离");
            await Press("RunStart");
            var fresh = model.Run!;
            Check(fresh.Active && !fresh.Allowed(model.Maps[0].Id) && fresh.Tx == 0,"重启不保留许可");
            await Press("RunStop");
            Check(!model.Active && fresh.Pending == 0,model.Status);
            await Press("RunStart");
            window.Close();
            Check(!model.Active && workspace.Tx == 0,"关闭时停止联动");
            Console.WriteLine("通过  M15 实窗 · 纯模拟入口/TX 0/0，隔离替身 TX 2，目标80、替身40，群组分离、撤权、事务、模式与关闭");
        }
        finally
        {
            if (window.IsVisible) window.Close();
            shell.Close();
            root.Delete(true);
        }
    }
}
