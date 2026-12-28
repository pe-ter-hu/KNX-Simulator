using System.Windows;
using Knx.ViewModels;
using Microsoft.Win32;

namespace Knx.Desktop;

public partial class ProductWindow : Window
{
    public ProductWindow(ProductViewModel model)
    {
        InitializeComponent();
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        DataContext = model;
        model.Pick = action =>
        {
            FileDialog dialog = action == "备份" ?
                new SaveFileDialog {Filter="产品库备份|*.knxlib",DefaultExt=".knxlib",Title="备份至新文件"} :
                new OpenFileDialog {Filter=action switch
                {
                    "来源" => "核对原始工程|*.knxproj",
                    "导入" => "授权产品包|*.knxprod",
                    _ => "产品库备份|*.knxlib;*.bak"
                }};
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        model.Confirm = text => EngineeringWindow.ReviewChange(this,text);
        Loaded += (_,_) => model.Reload.Execute(null);
        Closing += (_,e) => { if (model.Busy) { model.Cancel.Execute(null); e.Cancel=true; } };
    }
}
