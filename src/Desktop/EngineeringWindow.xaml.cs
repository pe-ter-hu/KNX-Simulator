using System.Windows;
using System.Windows.Controls;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class EngineeringWindow : Window
{
    public EngineeringWindow(ShellViewModel shell)
    {
        InitializeComponent();
        DataContext = shell;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        // 加载只读来源时禁止并发切换。关闭此窗口保留工作区和草稿。
        SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(shell.Loading))
            { Converter = new Invert() });
        shell.Manager.Pick = Pick;
        shell.Manager.Confirm = Review;
        Closed += (_, _) =>
        {
            shell.Manager.Pick = _ => null;
            shell.Manager.Confirm = message => MessageBox.Show(shellWindow, message, "工程管理",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        };
    }

    private static Window shellWindow => System.Windows.Application.Current.MainWindow;

    private string? Pick(string verb)
    {
        const string filter = "本地工程|*.knxwork";
        FileDialog dialog = verb == "另存为" ?
            new SaveFileDialog { Filter = filter, DefaultExt = ".knxwork", Title = "保存到新文件", CheckPathExists = true } :
            new OpenFileDialog { Filter = verb == "恢复" ? "工程备份|*.bak" : filter };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private bool Review(string description)
    {
        var dialog = new Window { Owner = this, Title = "核对工程变更", Width = 610, Height = 430,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(16), Background = System.Windows.Media.Brushes.White };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "确认", Style = (Style)FindResource("Primary") };
        ok.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = "取消", IsCancel = true, IsDefault = true });
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBox { Text = description, TextWrapping = TextWrapping.Wrap, IsReadOnly = true,
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.Content = panel;
        return dialog.ShowDialog() == true;
    }

    private sealed class Invert : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => value is false;
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
