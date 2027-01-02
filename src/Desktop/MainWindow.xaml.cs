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

    private EngineeringWindow? _manager;
    private void Manage(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel vm) return;
        if (_manager == null)
        {
            _manager = new EngineeringWindow(vm) { Owner = this };
            _manager.Closed += (_, _) => _manager = null;
            _manager.Show();
        }
        _manager.WindowState = WindowState.Normal;
        _manager.Activate();
    }

    private SimulationWindow? _simulation;
    private void Simulate(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        try
        {
            if (_simulation == null)
            {
                var root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KNX-Simulator");
                var model = new SimulationViewModel(shell.ReadContext, shell.Group.Events!, new(root));
                _simulation = new SimulationWindow(model) { Owner = this };
                _simulation.Closed += (_, _) => _simulation = null;
                _simulation.Show();
            }
            _simulation.WindowState = WindowState.Normal;
            _simulation.Activate();
        }
        catch (Exception ex)
        {
            _simulation = null;
            MessageBox.Show(this, ex.Message, "虚拟设备未能启动");
        }
    }

    private LinkageWindow? _linkage;
    private void OpenLinkage(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        try
        {
            if (_linkage == null)
            {
                var root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNX-Simulator");
                _linkage = new LinkageWindow(new LinkageViewModel(shell.LinkageContext,shell.Group,root)) { Owner = this };
                _linkage.Closed += (_,_) => _linkage = null;
                _linkage.Show();
            }
            _linkage.WindowState = WindowState.Normal;
            _linkage.Activate();
        }
        catch (Exception ex) { _linkage = null; MessageBox.Show(this,ex.Message,"设备联动未能启动"); }
    }

    private bool _closing, _released;
    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _released) return;
        if (_closing) { e.Cancel = true; return; }
        if (DataContext is ShellViewModel vm && !vm.Manager.AllowExit()) { e.Cancel = true; return; }
        _linkage?.Close();
        if (_linkage != null) { e.Cancel = true; return; }
        _simulation?.Close();
        if (_simulation != null) { e.Cancel = true; return; }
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
