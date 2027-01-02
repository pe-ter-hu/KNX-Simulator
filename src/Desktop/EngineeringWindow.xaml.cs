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
        Closing += (_, e) =>
        {
            if (shell.Manager.Importing) shell.Manager.CancelImport.Execute(null);
            else if (shell.Manager.Busy) e.Cancel = true;
        };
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
            new OpenFileDialog { Filter = verb == "导入" ? "ETS 工程|*.knxproj" : verb == "恢复" ? "工程备份|*.bak" : filter };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void ObserveSession(object sender,RoutedEventArgs args)
    {
        using var isolation = LinkageViewModel.Transactions.Enter();
        try { new SessionObservationWindow(((ShellViewModel)DataContext).Observation()) { Owner=this }.ShowDialog(); }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法观察当前会话"); }
    }

    private void OpenProgramming(object sender,RoutedEventArgs args)
    {
        using var isolation = LinkageViewModel.Transactions.Enter();
        try
        {
            var root=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNX-Simulator");
            var vm=((ShellViewModel)DataContext).Programming(System.IO.Path.Combine(root,"Products"),root);
            new ProgrammingWindow(vm) {Owner=this}.ShowDialog();
        }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法打开离线编程"); }
    }

    private void OpenDiagnostics(object sender, RoutedEventArgs args)
    {
        using var isolation = LinkageViewModel.Transactions.Enter();
        try
        {
            string root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNX-Simulator");
            var model = ((ShellViewModel)DataContext).Diagnostics(System.IO.Path.Combine(root,"Products"),
                System.IO.Path.Combine(root,"M12-Lab"));
            new DiagnosticWindow(model) { Owner=this }.ShowDialog();
        }
        catch (Exception ex) { MessageBox.Show(this,ex.Message,"无法打开设备诊断"); }
    }

    private void OpenParameters(object sender, RoutedEventArgs args)
    {
        var manager = ((ShellViewModel)DataContext).Manager;
        var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNX-Simulator","Products");
        new ParameterWindow(manager.Parameters(folder)) { Owner=this }.ShowDialog();
    }

    private void OpenProducts(object sender, RoutedEventArgs args)
    {
        var manager = ((ShellViewModel)DataContext).Manager;
        var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNX-Simulator","Products");
        var window = new ProductWindow(manager.Products(folder)) {Owner=this};
        window.ShowDialog();
    }

    private bool Review(string description) => ReviewChange(this,description);

    internal static bool ReviewChange(Window owner,string description)
    {
        bool programming = owner is ProgrammingWindow;
        bool import = !programming && description.Contains("ETS 工程导入预览");
        var dialog = new Window { Owner = owner, Title = programming ? "仅授权本机离线演练" :
            import ? "导入预览 · 请核对差异和未转换项" : "核对工程变更",
            Width = import || programming ? Math.Min(890, owner.Width) : 610,
            Height = import || programming ? Math.Min(640, owner.Height) : 430,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(16), Background = System.Windows.Media.Brushes.White };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (programming)
        {
            panel.Margin = new Thickness(0);
            panel.Children.Add(new TextBlock { Text = "核对离线任务    /    只操作本机替身，不写入设备或工程",
                FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = (System.Windows.Media.Brush)owner.FindResource("Ink"),
                Margin = new Thickness(16,16,16,8) });
            DockPanel.SetDock(panel.Children[0], Dock.Top);
            buttons.Margin = new Thickness(10);
        }
        var ok = new Button { Content = programming ? "授权本次离线任务入队" : "确认", Style = (Style)owner.FindResource("Primary") };
        ok.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = "取消", IsCancel = true, IsDefault = true });
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var details = new TextBox { Text = description, TextWrapping = TextWrapping.Wrap, IsReadOnly = true,
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (programming) details.Margin = new Thickness(16,0,16,0);
        panel.Children.Add(details);
        dialog.Content = panel;
        return dialog.ShowDialog() == true;
    }

    private sealed class Invert : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => value is false;
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
