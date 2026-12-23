using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Knx.ViewModels;

namespace Knx.Desktop;

public partial class MonitorView : UserControl
{
    public MonitorView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => BindColumns(e.NewValue as MonitorViewModel);
    }

    private void BindColumns(MonitorViewModel? page)
    {
        Records.Columns.Clear();
        if (page == null) return;
        var converter = new BooleanToVisibilityConverter();
        foreach (var option in page.Columns)
        {
            var column = new DataGridTextColumn
            {
                Header = option.Header,
                Width = new DataGridLength(option.Width),
                Binding = new Binding(option.Path) { Mode = BindingMode.OneWay }
            };
            // DataGridColumn 不继承可视树的数据上下文，显式绑定本页列状态。
            BindingOperations.SetBinding(column, DataGridColumn.VisibilityProperty,
                new Binding(nameof(ColumnOption.Shown)) { Source = option, Converter = converter });
            Records.Columns.Add(column);
        }
    }

    private void OpenColumns(object sender, RoutedEventArgs e) => ColumnPopup.IsOpen = true;

    private void CopyHex(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string hex } || hex.Length == 0) return;
        try { Clipboard.SetText(hex); }
        catch (ExternalException) { MessageBox.Show("剪贴板正忙，请稍后再试。", "复制原始字节"); }
    }
}
