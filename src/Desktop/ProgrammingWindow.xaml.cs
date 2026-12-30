using System.Windows;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class ProgrammingWindow : Window
{
    public ProgrammingWindow(ProgrammingViewModel model)
    {
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        DataContext=model;
        model.Pick=()=>
        {
            var dialog=new OpenFileDialog { Filter="同版授权产品包|*.knxprod" };
            return dialog.ShowDialog(this)==true ? dialog.FileName : null;
        };
        model.Save=()=>
        {
            var dialog=new SaveFileDialog {Filter="离线演练报告|*.txt",DefaultExt=".txt",FileName="编程演练.txt"};
            return dialog.ShowDialog(this)==true ? dialog.FileName : null;
        };
        model.Confirm=text=>EngineeringWindow.ReviewChange(this,text);
        Closing+=(_,e)=>{ if (model.Busy) { model.Cancel.Execute(null); e.Cancel=true; } };
        Closed+=(_,_)=>model.Dispose();
    }
}
