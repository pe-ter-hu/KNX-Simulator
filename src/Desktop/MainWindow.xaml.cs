using System.Windows;
using Knx.ViewModels;

namespace Knx.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as ShellViewModel)?.Close();
        base.OnClosed(e);
    }
}
