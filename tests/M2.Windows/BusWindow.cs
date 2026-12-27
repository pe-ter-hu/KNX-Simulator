using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Knx.Application;
using Knx.Core.Contracts;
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
            vm.ActiveTab = 0;
            layout();
            click(group, "RecordButton");
            vm.ActiveTab = 1;
            layout();
            vm.Speed = 0.25;
            click(window, "PlayButton");
            click(window, "PauseReplayButton");
            Check(vm.State.Contains("暂停") && vm.Bus.DisplayState.Contains("不完整"), "回放暂停，证据尚不完整");
            click(window, "PlayButton");
            await wait(() => grid.Items.Count == 16 && vm.State.Contains("离线就绪"), "历史读完");
            grid.SelectedIndex = 10;
            grid.ScrollIntoView(grid.Items[10]);
            layout();
            Check(vm.Bus.Selected?.Direction == "TX 历史" && vm.Bus.Selected.Trace.Contains("原会话")
                && ((Button)group.FindName("WriteButton")).Command == null, "原始 TX 和禁发");
            Check(!vm.Bus.DisplayState.Contains("不完整"), "完整读完后解除缺口提示");
            Snapshot(window, "M5-Replay");
            vm.ActiveTab = 0;
            layout();
            var groups = (DataGrid)group.FindName("Records");
            groups.SelectedIndex = 4;
            layout();
            Check(vm.Group.Selected?.Sequence == 5, "历史群组选中 L05");
            click(group, "CountDptButton");
            Check(vm.Group.Selected?.Dpt == "5.010", "历史手选");
            click(group, "ResetDptButton");
            layout();
            Check(vm.Group.Selected?.Dpt == "5.001" && vm.Group.Selected.Record.Interpretation.DptSource == "样例索引",
                "撤销恢复样例索引");
            Snapshot(window, "M5-Reset");
            vm.ActiveTab = 1;
            layout();
            click(window, "PlayButton");
            click(window, "StopReplayButton");
            Check(vm.State.Contains("禁止发送"), "停止禁发");
            click(window, "EndButton");
            Check(!vm.ShowPlayback && vm.State.Contains("未连接"), "结束会话");
            Console.WriteLine("通过  M5 WPF 总线扩展列、确认筛选、定位、保存、回放缺口提示、撤销恢复样例索引及禁发");
        }
        finally { await vm.CloseAsync(); dir.Delete(true); }

        var samples = new SampleSource().Load(Mode.Link, true);
        var q = samples.Single(x => x.InputId == "L11");
        var positive = samples.Single(x => x.InputId == "L12");
        var negative = positive with { Bytes = positive.Bytes.SetItem(2, 0xBD) };
        var workspace = new OfflineWorkspace(new ConfirmationSource([q, positive, negative]), inputCapacity: 2);
        var overflow = new ShellViewModel(workspace, _ => true);
        window.DataContext = overflow;
        layout();
        try
        {
            click(window, "LoadButton");
            overflow.ActiveTab = 0;
            layout();
            click(group, "RecordButton");
            overflow.ActiveTab = 1;
            layout();
            click(bus, "RecordButton");
            click(window, "FillButton");
            Check(grid.Items.Count == 2 && overflow.Bus.Dropped == 1 && overflow.Bus.DisplayState.Contains("缺口"),
                "入队尾弃与缺口提示");
            grid.SelectedIndex = 1;
            layout();
            Check(overflow.Bus.Selected?.Confirmation == "链路肯定", "单帧确认保留");
            overflow.ActiveTab = 0;
            layout();
            ((DataGrid)group.FindName("Records")).SelectedIndex = 0;
            layout();
            var evidence = ((TextBlock)group.FindName("ConfirmationText")).Text;
            Check(evidence.Contains("证据不足") && !evidence.Contains("→"), "尾部丢弃不引用唯一确认");
            Snapshot(window, "M5-InputLoss");
            Console.WriteLine("通过  M5 WPF 入队尾弃、单帧肯定和群组证据不足");
        }
        finally { await overflow.CloseAsync(); }
    }
}
