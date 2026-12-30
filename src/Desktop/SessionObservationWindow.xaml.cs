using System.Windows;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class SessionObservationWindow : Window
{
    public SessionObservationWindow(SessionObservationViewModel model)
    {
        InitializeComponent();
        DataContext=model;
        model.Confirm=preview=>MessageBox.Show(this,preview+"\n确认有权观察此范围？","观察预览",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        model.Pick=()=>
        {
            var dialog=new SaveFileDialog { Filter="会话观察报告|*.txt",DefaultExt=".txt" };
            return dialog.ShowDialog(this)==true?dialog.FileName:null;
        };
        Closing+=(_,_)=>model.Cancel.Execute(null);
    }
}
