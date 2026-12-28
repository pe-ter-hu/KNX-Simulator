using System.Windows;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class ParameterWindow : Window
{
    public ParameterWindow(ParameterViewModel model)
    {
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        DataContext=model;
        model.Pick=()=>
        {
            var dialog=new OpenFileDialog {Filter="同版授权产品包|*.knxprod"};
            return dialog.ShowDialog(this)==true ? dialog.FileName : null;
        };
        model.Confirm=text=>EngineeringWindow.ReviewChange(this,text);
        Closing+=(_,e)=>e.Cancel=model.Busy || model.Modified && !model.Confirm("放弃尚未提交的参数和对象草稿？");
    }
}
