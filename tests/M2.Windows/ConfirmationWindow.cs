using System.Windows;
using System.Windows.Controls;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Desktop;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private sealed class ConfirmationSource(Sample[] rows) : ISampleSource
    {
        public IReadOnlyList<Sample> Load(Mode mode, bool withIndex) => rows;
    }

    private static async Task VerifyConfirmationsAsync(MainWindow window, MonitorView group, MonitorView bus,
        DataGrid grid, DataGrid other, Action layout, Action<FrameworkElement, string> click)
    {
        var samples = new SampleSource().Load(Mode.Link, true);
        var req = samples.Single(x => x.InputId == "L11");
        var con = samples.Single(x => x.InputId == "L12");
        var evidence = (TextBlock)group.FindName("ConfirmationText");
        async Task Show(Sample[] input, string expected, bool linked)
        {
            var vm = new ShellViewModel(new OfflineWorkspace(new ConfirmationSource(input)), _ => true);
            window.DataContext = vm;
            layout();
            try
            {
                click(window, "LoadButton");
                click(group, "RecordButton");
                vm.ActiveTab = 1;
                layout();
                click(bus, "RecordButton");
                vm.ActiveTab = 0;
                layout();
                click(window, "FillButton");
                Check(grid.Items.Count == input.Length - 1 && other.Items.Count == input.Length, "两页保留原行数");
                for (int i = 0; i < grid.Items.Count; i++)
                {
                    grid.SelectedIndex = i;
                    layout();
                    Check(evidence.Text.Contains(expected) && evidence.Text.Contains("→ 总线") == linked, "确认关联提示 " + expected);
                }
                vm.ActiveTab = 1;
                layout();
                other.SelectedIndex = input.Length - 1;
                layout();
                Check(vm.Bus.Selected?.Confirmation == "链路肯定", "独立保留确认帧自身字段");
                if (linked) click(bus, "ClearButton");
                vm.ActiveTab = 0;
                layout();
                if (linked)
                    Check(evidence.Text.Contains("证据不足") && !evidence.Text.Contains("链路肯定") &&
                        grid.SelectedIndex == 0 && other.Items.Count == 0, "清除总线后刷新群组证据并保持选择");
            }
            finally { await vm.CloseAsync(); }
        }

        await Show([req, con], "REQ-01 → 总线 #2 · 链路肯定", true);
        await Show([req, req, con], "多个请求", false);
        await Show([req, con with { Direction = Direction.Unknown }], "方向异常", false);
        Console.WriteLine("通过  M4 WPF 双向唯一、重复请求、未知确认方向、独立字段及清除后提示");
    }
}
