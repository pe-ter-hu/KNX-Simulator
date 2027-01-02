using System.Windows;
using System.Windows.Threading;

namespace Knx.Desktop;

public partial class LinkageWindow : Window
{
    public LinkageWindow(LinkageViewModel model)
    {
        InitializeComponent();
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        DataContext = model;
        model.Confirm = message => MessageBox.Show(this,message,"设备联动 · 隔离演练",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes;
        var clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        void Tick(object? sender,EventArgs e) => model.Pulse();
        clock.Tick += Tick;
        clock.Start();
        Closing += (_,e) =>
        {
            if (model.Dirty && !model.Confirm("映射尚未保存，确认放弃修改并停止联动？")) e.Cancel = true;
        };
        Closed += (_,_) =>
        {
            clock.Stop();
            clock.Tick -= Tick;
            model.Dispose();
        };
    }
}
