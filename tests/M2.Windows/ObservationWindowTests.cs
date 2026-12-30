using System.Windows;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Desktop;
using Knx.Projects;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyObservation(MainWindow main,Action layout,Action<FrameworkElement,string> click)
    {
        var provider=new TestLinks();
        await using var live=new OnlineWorkspace(provider,new(Transport.Routing,"loop","224.0.23.12"));
        var editor=live.Projects.Editor;
        editor.Create("观察测试");
        Guid id=default;
        foreach(var kind in new[]{Kind.区域,Kind.线路,Kind.设备})
        {
            var n=new Node(Guid.NewGuid(),kind,kind.ToString(),id,1);
            editor.Apply(editor.Add(n),true);
            id=n.Id;
        }
        live.Connect();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while(live.Current==null || provider.Stream==null) await Task.Delay(10,deadline.Token);
        var vm=new SessionObservationViewModel(live,id,()=>true);
        var view=new SessionObservationWindow(vm){ Owner=main };
        try
        {
            view.Show(); layout();
            vm.Confirm=_=>false;
            click(view,"ObserveButton");
            await vm.Pending;
            Check(vm.Status=="未执行","拒绝预览");
            vm.Confirm=p=>p.Contains("1.1.1") && p.Contains("只观察");
            click(view,"ObserveButton");
            click(view,"StopObservation");
            await vm.Pending;
            Check(vm.Status=="用户取消","观察窗口取消");
            click(view,"ObserveButton");
            provider.Stream.Deliver(Direction.RX,RawFormat.KnxNetIp,
                Convert.FromHexString("0610053000132900B060110111FE0303400701"),6,13);
            await vm.Pending;
            layout();
            Check(vm.Status=="已响应" && vm.Report.Contains("DD0 0701") && live.Tx==0,"实窗被动 DD0");
            Snapshot(view,"M12-Session");
            click(view,"ObserveButton");
            foreach(var value in new[]{"0701","0702"})
                provider.Stream.Deliver(Direction.RX,RawFormat.KnxNetIp,
                    Convert.FromHexString("0610053000132900B060110111FE030340"+value),6,13);
            await vm.Pending;
            layout();
            Check(vm.Status=="请求被拒绝" && vm.Report.Contains("03400701") && vm.Report.Contains("03400702") &&
                ((System.Windows.Controls.TextBlock)view.FindName("ObservationDetail")).Text.Contains("冲突"),"实窗展示冲突及双份报文");
            Snapshot(view,"M12-Conflict");
            string file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid()+".txt");
            try
            {
                vm.Pick=()=>file;
                vm.Export.Execute(null);
                Check(System.IO.File.ReadAllText(file)==vm.Report,"冲突报告");
            }
            finally { System.IO.File.Delete(file); }
            click(view,"ObserveButton");
            Check(vm.Detail=="" && vm.Report=="","重新预览不沿用冲突状态");
            click(view,"StopObservation");
            await vm.Pending;
            Check(vm.Status=="用户取消" && live.Tx==0,"冲突后可人工重新预览和取消");
            Console.WriteLine("通过  M12 WPF 冲突拒绝、双份证据、报告导出、重开观察及取消");
            Console.WriteLine("通过  M12 WPF 会话预览、拒绝、取消、DD0 观察及零发送");
        }
        finally { view.Close(); }
    }
}
