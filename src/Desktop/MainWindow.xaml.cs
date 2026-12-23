using System.Windows;
using Knx.ViewModels;

namespace Knx.Desktop;

public partial class MainWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _refresh = new()
        { Interval = TimeSpan.FromMilliseconds(50) };

    public MainWindow()
    {
        InitializeComponent();
        _refresh.Tick += (_, _) => (DataContext as ShellViewModel)?.RefreshLive();
        _refresh.Start();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    protected override void OnClosed(EventArgs e)
    {
        _refresh.Stop();
        (DataContext as ShellViewModel)?.Close();
        base.OnClosed(e);
    }
}
