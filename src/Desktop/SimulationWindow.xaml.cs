using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

namespace Knx.Desktop;

public partial class SimulationWindow : Window
{
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly SimulationViewModel _model;

    public SimulationWindow(SimulationViewModel model)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        DataContext = _model = model;
        model.Confirm = prompt => EngineeringWindow.ReviewChange(this, prompt);
        model.PropertyChanged += UpdateClock;
        _clock.Tick += Tick;
        Closing += (_, e) => { if (!model.AllowClose()) e.Cancel = true; };
        Closed += (_, _) =>
        {
            _clock.Stop();
            _clock.Tick -= Tick;
            model.PropertyChanged -= UpdateClock;
            model.Dispose();
        };
    }

    private void UpdateClock(object? sender, PropertyChangedEventArgs args)
    {
        if (_clock.IsEnabled != _model.Active) _clock.IsEnabled = _model.Active;
    }
    private void Tick(object? sender, EventArgs args) => _model.Pulse();
}
