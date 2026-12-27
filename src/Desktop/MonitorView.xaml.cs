using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Knx.ViewModels;

namespace Knx.Desktop;

public partial class MonitorView : UserControl
{
    private bool _updatingGrid;

    public MonitorView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MonitorViewModel old)
                PropertyChangedEventManager.RemoveHandler(old, OnPageChanged, "");
            var page = e.NewValue as MonitorViewModel;
            BindColumns(page);
            if (page != null) PropertyChangedEventManager.AddHandler(page, OnPageChanged, "");
            SyncGrid(page);
        };
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MonitorViewModel.Columns)) BindColumns(sender as MonitorViewModel);
        if (e.PropertyName is "" or nameof(MonitorViewModel.Rows) or nameof(MonitorViewModel.Selected))
            SyncGrid(sender as MonitorViewModel);
        if (e.PropertyName == nameof(MonitorViewModel.LocationStatus) &&
            sender is MonitorViewModel { Selected: { } selected, LocationStatus.Length: > 0 } && Records.Items.Contains(selected))
            Records.ScrollIntoView(selected);
    }

    // 更换 ItemsSource 会让 DataGrid 先取消选择。把这两步作为一次视图更新，
    // 避免把中间状态当成用户取消选择。按捕获键查找的工作由视图模型完成。
    private void SyncGrid(MonitorViewModel? page)
    {
        _updatingGrid = true;
        try
        {
            if (!ReferenceEquals(Records.ItemsSource, page?.Rows)) Records.ItemsSource = page?.Rows;
            if (!ReferenceEquals(Records.SelectedItem, page?.Selected)) Records.SelectedItem = page?.Selected;
        }
        finally { _updatingGrid = false; }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingGrid && DataContext is MonitorViewModel page)
            page.Selected = Records.SelectedItem as RowViewModel;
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
