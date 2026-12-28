using Knx.Application;
using Knx.Projects;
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
        await VerifyProductRejections(owner,manager,folder,layout,click);
    }

    private static async Task VerifyProductRejections(EngineeringWindow owner, EngineeringViewModel manager,
        string folder, Action layout, Action<FrameworkElement,string> click)
    {
        var home=Directory.CreateDirectory(Path.Combine(folder,"修订")).FullName;
        string PathOf(string file)=>Path.Combine(home,file);
        var db=ProductLibrary.Open(home);
        foreach(int v in new[]{9,12})
        {
            var path=PathOf(v+".knxprod");
            RevisionFixture.Package(path,v,v==9 ? "MediumTypes=\"MT-0\"" : "MediumTypes=\"MT-2\"");
            db=db.Commit(db.PreviewImport(path),true);
        }
        var editor=new ProjectSession().Editor;
        var source=PathOf("无关联.knxproj");
        var project=PathOf("改名.knxwork");
        RevisionFixture.Unlinked(source);
        editor.ApplyImport(editor.PreviewImport(source),project,true);
        editor.Apply(editor.Info("改名","普通备注"),true);
        editor.Save();
        editor.Open(project);
        foreach(bool imported in new[]{true,false})
        {
            var model=imported ? new ProductViewModel(editor,home) : manager.Products(home);
            var window=new ProductWindow(model) {Owner=owner};
            var good=PathOf("正常.knxlib");
            var bad=PathOf("异常.knxlib");
            int prompts=0;
            model.Pick=_=>bad;
            model.Confirm=_=>{prompts++;return true;};
            async Task Wait()
            {
                await model.Pending.WaitAsync(TimeSpan.FromSeconds(15));
                layout();
                window.UpdateLayout();
            }
            async Task Bind(int version)
            {
                ((ListBox)window.FindName("ProductList")).SelectedItem=model.Results.Single(e=>e.Key.Version==version);
                ((ComboBox)window.FindName("ProductDevice")).SelectedIndex=0;
                layout();
                click(window,"BindProduct");
                await Wait();
            }
            try
            {
                window.Show();
                layout();
                await Wait();
                await Bind(9);
                if(imported)
                {
                    Check(prompts==0 && model.Status.Contains("设备缺少") && ProductLibrary.Open(home).Pins.Length==0,model.Status);
                    Snapshot(window,"M10-F01");
                    continue;
                }
                Check(prompts==1 && model.Binding.Contains("A9 v9"),model.Status+" "+model.Binding);
                db=ProductLibrary.Open(home);
                db.Backup(good);
                RevisionFixture.Change(good,bad,d=>RevisionFixture.Attribute(d,"D","WriteFlag=\"Enabled\"","WriteFlag=\"Disabled\""));
                var files=new[]{PathOf("products.json"),PathOf("products.json.bak"),good}.ToDictionary(x=>x,File.ReadAllBytes);
                void Rejected(string message,string name)
                {
                    Check(prompts==1 && model.Status.Contains(message) && model.Binding.Contains("A9 v9") &&
                        ProductLibrary.Open(home).Pins.SequenceEqual(db.Pins) &&
                        files.All(x=>x.Value.SequenceEqual(File.ReadAllBytes(x.Key))),model.Status+" "+model.Binding);
                    Snapshot(window,name);
                }
                await Bind(12);
                Rejected("MediumTypes","M10-F02");
                click(window,"RestoreProducts");
                await Wait();
                Rejected("产品静态字段","M10-F03");
            }
            finally { window.Close(); }
        }
        Console.WriteLine("通过  M10-F01～F03 WPF 无来源、异介质、异常备份均在确认前拒绝，固定版本及文件保持");
    }
}
