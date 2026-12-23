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
            MessageBox.Show(window, prompt, "KNX Simulator · 离线操作",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
        window.Show();
    }
}
