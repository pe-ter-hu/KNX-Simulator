using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Knx.Application;
using Knx.Desktop;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyBusAsync(MainWindow window, MonitorView group, MonitorView bus,
        DataGrid grid, Action layout, Action<FrameworkElement, string> click, Func<Func<bool>, string, Task> wait)
    {
        var dir = Directory.CreateTempSubdirectory();
        string path = Path.Combine(dir.FullName, "总线.knxbus");
        var vm = new ShellViewModel(new OfflineWorkspace(new SampleSource()), _ => true,
            chooseBus: _ => path, chooseHistory: () => path);
        window.DataContext = vm;
        layout();
        try
        {
            click(window, "LoadButton");
            vm.ActiveTab = 1;
            layout();
            click(bus, "RecordButton");
            click(window, "FillButton");
            ((CheckBox)bus.FindName("ExtraColumns")).SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            layout();
            Check(grid.Columns.Count == 20 && grid.Items.Count == 16, "总线扩展列");
            var ack = (ComboBox)bus.FindName("AckFilter");
            ack.SetCurrentValue(Selector.SelectedItemProperty, "链路否定");
            layout();
            Check(grid.Items.Count == 1 && vm.Bus.Rows[0].Sequence == 14, "确认筛选");
            ((TextBox)bus.FindName("PositionBox")).SetCurrentValue(TextBox.TextProperty, "14");
            click(bus, "LocateButton");
            Check(grid.SelectedIndex == 0 && vm.Bus.Selected?.Confirmation == "链路否定", "总线定位");
            click(bus, "ExportAllButton");
            await vm.Bus.ExportTask.WaitAsync(TimeSpan.FromSeconds(5));
            Check(File.Exists(path), "筛选时保存全部");
            click(window, "OpenBusButton");
            await vm.Pending.WaitAsync(TimeSpan.FromSeconds(5));
            layout();
            Check(vm.ShowPlayback && !vm.ShowSources && vm.HistoryName == "总线.knxbus" && grid.Items.Count == 0 && !vm.Load.CanExecute(null), "独立历史会话");
            click(bus, "RecordButton");
            vm.Speed = 0.25;
            click(window, "PlayButton");
            click(window, "PauseReplayButton");
            Check(vm.State.Contains("暂停"), "回放暂停");
            click(window, "PlayButton");
            await wait(() => grid.Items.Count == 16 && vm.State.Contains("离线就绪"), "历史读完");
            grid.SelectedIndex = 10;
            grid.ScrollIntoView(grid.Items[10]);
            layout();
            Check(vm.Bus.Selected?.Direction == "TX 历史" && vm.Bus.Selected.Trace.Contains("原会话")
                && ((Button)group.FindName("WriteButton")).Command == null, "原始 TX 和禁发");
            Snapshot(window, "M5-Replay");
            click(window, "PlayButton");
            click(window, "StopReplayButton");
            Check(vm.State.Contains("禁止发送"), "停止禁发");
            click(window, "EndButton");
            Check(!vm.ShowPlayback && vm.State.Contains("未连接"), "结束会话");
            Console.WriteLine("通过  M5 WPF 总线扩展列、确认筛选、定位、保存及历史回放禁发");
        }
        finally { await vm.CloseAsync(); dir.Delete(true); }
    }
}
