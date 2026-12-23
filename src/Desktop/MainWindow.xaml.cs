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

    private bool _closing, _released;
    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _released) return;
        if (_closing) { e.Cancel = true; return; }
        _closing = true;
        _refresh.Stop();
        if (DataContext is not ShellViewModel shell) return;
        var release = shell.CloseAsync();
        if (release.IsCompletedSuccessfully) { _released = true; return; }
        e.Cancel = true;
        IsEnabled = false;
        await Task.Yield();
        await release;
        _released = true;
        Close();
    }
}
