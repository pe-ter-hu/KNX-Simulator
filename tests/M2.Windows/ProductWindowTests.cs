using System.IO;
using System.Windows;
using System.Windows.Controls;
using Knx.Desktop;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyProducts(EngineeringWindow owner, EngineeringViewModel manager,
        string folder, Action layout, Action<FrameworkElement,string> click)
    {
        Check(((Button)owner.FindName("ProductLibrary")).IsVisible,"产品库入口");
        var model=manager.Products(folder);
        var window=new ProductWindow(model) {Owner=owner};
        var path=Path.Combine(folder,"样本.knxprod");
        Fixture.Product(path);
        bool accept=false;
        model.Pick=action => action=="备份" ? Path.Combine(folder,"验证.knxlib") : path;
        model.Confirm=text=>text.Contains("预览") && accept;
        async Task Wait()
        {
            await model.Pending.WaitAsync(TimeSpan.FromSeconds(15));
            layout();
            window.UpdateLayout();
            Check(!model.Status.Contains("失败"),model.Status);
        }
        try
        {
            window.Show();
            layout();
            await Wait();
            click(window,"ImportProduct");
            await Wait();
            Check(model.Results.Length==0 && model.Report.Contains("合成开关"),"产品预览取消");
            accept=true;
            click(window,"ImportProduct");
            await Wait();
            var list=(ListBox)window.FindName("ProductList");
            Check(list.Items.Count==1,model.Status);
            list.SelectedIndex=0;
            ((ComboBox)window.FindName("ProductDevice")).SelectedIndex=0;
            layout();
            Check(model.Fields.Count()==2 && model.Details.Contains("M-0001_A"),"产品详情与对象");
            click(window,"BindProduct");
            await Wait();
            Check(model.Binding.Contains("M-0001_A"),model.Status+" "+model.Binding);
            list.SelectedIndex=0;
            layout();
            var table=(DataGrid)window.FindName("StaticFields");
            table.UpdateLayout();
            var content=(TextBlock)table.Columns[3].GetCellContent(table.Items[0]);
            Check(content.TextWrapping==TextWrapping.Wrap && content.ActualHeight>content.FontSize*2 &&
                content.Text.Contains("DatapointType") && content.Text==content.ToolTip?.ToString(),"长属性须换行并提供全文");
            Snapshot(window,"M10-Products");
            click(window,"BackupProducts");
            await Wait();
            Check(File.Exists(Path.Combine(folder,"验证.knxlib")),"产品备份");
            Console.WriteLine("通过  M10 WPF 预览取消、确认导入、目录、详情、工程绑定和备份");
        }
        finally { window.Close(); }
    }
}
