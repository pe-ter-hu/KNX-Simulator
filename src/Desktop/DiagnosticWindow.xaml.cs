using System.Windows;
using System.Windows.Controls;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class DiagnosticWindow : Window
{
    public DiagnosticWindow(DiagnosticViewModel model)
    {
        InitializeComponent();
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        DataContext = model;
        model.Confirm = text => MessageBox.Show(this,text,"确认本次模拟操作",
            MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) == MessageBoxResult.Yes;
        model.ConfirmLocal = text => MessageBox.Show(this,text,"确认修改本地工程地址",
            MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) == MessageBoxResult.Yes;
        model.Pick = () =>
        {
            var picker = new SaveFileDialog { Filter="新建模拟报告|*.txt",DefaultExt=".txt" };
            return picker.ShowDialog(this) == true ? picker.FileName : null;
        };
        Closing += (_,e) =>
        {
            if (!model.Busy) return;
            e.Cancel = true;
            model.Cancel.Execute(null);
        };
    }

    private void OpenInspection(object sender,RoutedEventArgs e)
    {
        if(DataContext is DiagnosticViewModel {Ready:true} vm)
            new InspectionWindow(vm.Inspection){Owner=this}.ShowDialog();
    }

    private void ShowLatest(object sender, TextChangedEventArgs args) => ((TextBox)sender).ScrollToEnd();
}
