using System.Windows;
using Knx.Application;
using Knx.Offline;
using Knx.ViewModels;

namespace Knx.Desktop;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        var workspace = new OfflineWorkspace(new SampleSource());
        window.DataContext = new ShellViewModel(workspace, prompt =>
            MessageBox.Show(window, prompt, "KNX Simulator · 操作确认",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes, new DesktopLinks(),
            filtered =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "JSON 群组快照|*.json|CSV 群组记录|*.csv",
                    Title = filtered ? "导出群组筛选结果" : "导出全部群组留存记录",
                    FileName = $"群组-{(filtered ? "筛选" : "全部")}-{DateTime.Now:yyyyMMdd-HHmmss}",
                    AddExtension = true, OverwritePrompt = true
                };
                return dialog.ShowDialog(window) == true ? dialog.FileName : null;
            },
            filtered =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "总线历史（含工程时 v3）|*.knxbus", DefaultExt = ".knxbus", OverwritePrompt = true,
                    FileName = $"总线-{(filtered ? "筛选" : "全部")}-{DateTime.Now:yyyyMMdd-HHmmss}"
                };
                return dialog.ShowDialog(window) == true ? dialog.FileName : null;
            },
            () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "总线历史 v1 ～ v3|*.knxbus", CheckFileExists = true };
                return dialog.ShowDialog(window) == true ? dialog.FileName : null;
            },
            () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = "ETS 只读文件|*.knxproj;*.knxprod|工程|*.knxproj|产品|*.knxprod",
                    Title = "载入未加密工程或产品 · 仅影响后续记录", CheckFileExists = true
                };
                return dialog.ShowDialog(window) == true ? dialog.FileName : null;
            });
        window.Show();
    }
}
