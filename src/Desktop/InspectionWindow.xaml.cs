using System.Windows;
using Knx.Application;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class InspectionWindow : Window
{
    public InspectionWindow(ManagementInspection inspection)
    {
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        DataContext=new InspectionViewModel(inspection,DesktopLinks.OfflineFormats())
        {
            Pick=()=>
            {
                var picker=new SaveFileDialog{Filter="离线核验报告|*.txt",DefaultExt=".txt"};
                return picker.ShowDialog(this)==true ? picker.FileName : null;
            }
        };
    }
}
