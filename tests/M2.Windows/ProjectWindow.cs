global using System.IO;
using System.Windows;
using System.Windows.Controls;
using Knx.Application;
using Knx.Desktop;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyProjectAsync(MainWindow window, MonitorView group, MonitorView bus,
        DataGrid grid, DataGrid other, Action layout, Action<FrameworkElement, string> click)
    {
        var dir = Directory.CreateTempSubdirectory();
        string FileAt(string name) => Path.Combine(dir.FullName, name);
        string next = FileAt("甲.knxproj");
        var workspace = new OfflineWorkspace(new SampleSource());
        var vm = new ShellViewModel(workspace, _ => true, chooseBus: _ => FileAt("labels.knxbus"),
            chooseProject: () => next) { IncludeIndex = false };
        var status = (TextBlock)window.FindName("ProjectMessage");
        async Task Import()
        {
            click(window, "OpenProjectButton");
            await vm.ProjectTask.WaitAsync(TimeSpan.FromSeconds(10));
            layout();
            Check(status.IsVisible && status.Text == vm.ProjectStatus && !vm.Loading, "加载结果绑定");
        }
        try
        {
            window.Width = window.MinWidth = 1560;
            window.Height = 850;
            window.DataContext = vm;
            layout();
            Fixture.Project(next, "甲");
            await Import();
            Check(vm.IndexState.Contains("甲"), "工程甲");
            click(window, "LoadButton");
            click(group, "RecordButton");
            vm.ActiveTab = 1;
            layout();
            click(bus, "RecordButton");
            click(window, "StepButton");
            click(window, "StepButton");
            next = FileAt("乙.knxproj");
            Fixture.Project(next, "乙", "DPST-5-1");
            await Import();
            click(window, "StepButton");
            Check(vm.IndexState.Contains("乙") && other.Items.Count == 3, "切换乙保持记录");
            other.SelectedIndex = 2;
            layout();
            Check(vm.Bus.Selected?.Evidence.Contains("乙灯") == true &&
                vm.Bus.Selected.Evidence.Contains("O-1_R-1"), "总线名称及对象");
            Snapshot(window, "M6-Bus");
            vm.ActiveTab = 0;
            layout();
            grid.SelectedIndex = 1;
            layout();
            Check(vm.Group.Selected is { SourceName: "—", TargetName: "甲灯", Dpt: "1.001", Value: "开" }, "甲历史行");
            click(group, "ManualDptButton");
            Check(vm.Group.Selected?.Dpt == "5.001" && ((RowViewModel)other.Items[1]).Dpt == "1.001", "手选隔离");
            click(group, "ResetDptButton");
            Check(vm.Group.Selected?.Dpt == "1.001" && ((RowViewModel)grid.Items[2]).Value.Contains("位宽不符"),
                "撤销分别恢复甲乙");
            Snapshot(window, "M6-Projects");
            next = FileAt("坏.knxproj");
            File.WriteAllBytes(next, [0]);
            await Import();
            Check(status.Text.Contains("失败") && vm.IndexState.Contains("乙") && workspace.Tx == 0, "错误保留乙");
            Snapshot(window, "M6-Failure");
            click(window, "ClearProjectButton");
            Check(vm.IndexState == "无工程" && grid.Items.Count == 3, "卸载保留历史");
            next = FileAt("键盘.knxproj");
            Fixture.Project(next, "密码键盘");
            await Import();
            vm.ActiveTab = 1;
            layout();
            click(window, "StepButton");
            other.SelectedIndex = 3;
            layout();
            click(bus, "ExportAllButton");
            await vm.Bus.ExportTask.WaitAsync(TimeSpan.FromSeconds(10));
            var saved = await Knx.Diagnostics.BusHistory.OpenAsync(FileAt("labels.knxbus"));
            Check(saved.Rows.Count == 4 && saved.Rows[3].Interpretation.Project?.Name == "密码键盘" &&
                saved.Rows[1].Interpretation.Project?.Name == "甲", "业务名称混合历史保存");
            next = FileAt("错层.knxproj");
            Fixture.Zip(next,
                ("P-0002/project.xml", Fixture.Xml("""<Project Id="P-0002"><ProjectInformation Name="乙" GroupAddressStyle="ThreeLevel"/></Project>""")),
                ("P-0002/0.xml", Fixture.Xml("""<Project Id="P-0002"><Installations><Installation><Extra><Topology/><GroupAddresses/></Extra></Installation></Installations></Project>""")));
            await Import();
            Check(status.Text.Contains("层次") && vm.IndexState.Contains("密码键盘") &&
                other.Items.Count == 4 && grid.Items.Count == 4, "错层保旧与双页留存");
            Snapshot(window, "M6-Structure");
            next = FileAt("取消.knxproj");
            Fixture.Project(next, "甲", extra: string.Concat(Enumerable.Range(10, 5000)
                .Select(i => $"<GroupAddress Id='P-0001-0_GA-{i}' Address='{10000 + i}'/>")));
            vm.OpenProject.Execute(null);
            vm.CancelProject.Execute(null);
            await vm.ProjectTask.WaitAsync(TimeSpan.FromSeconds(10));
            layout();
            Check(status.Text.Contains("取消") && vm.IndexState.Contains("密码键盘") &&
                workspace.Tx == 0 && other.Items.Count == 4, "取消保旧且零发送");
            Console.WriteLine("通过  M6 WPF 错层保旧、取消命令、密码键盘混合历史保存和回读");
            Console.WriteLine("通过  M6 WPF 导入、切换、工程名称、双页对象、手选撤销、失败提示及卸载");
        }
        finally { await vm.CloseAsync(); dir.Delete(true); }
    }
}
