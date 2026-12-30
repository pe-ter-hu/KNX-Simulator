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

            const string page="2900B060110111FE0B03D600473001000000010003",
                late="2900B060110111FE0703D6004710030004";
            var report=(System.Windows.Controls.TextBox)view.FindName("ObservationReport");
            var detail=(System.Windows.Controls.TextBlock)view.FindName("ObservationDetail");
            var export=(System.Windows.Controls.Button)view.FindName("ObservationExport");
            vm.Query=SessionQuery.设备与应用;
            layout();
            void Respond(string raw)
            {
                int length=raw.Length/2;
                provider.Stream!.Deliver(Direction.RX,RawFormat.KnxNetIp,
                    Convert.FromHexString($"06100530{length+6:X4}"+raw),6,length);
            }
            foreach(bool conflict in new[]{false,true})
            {
                click(view,"ObserveButton");
                Check(report.Text=="" && detail.Text=="" && !export.IsEnabled,"观察时清除历史且禁用导出");
                Respond("2900B060110111FE0703D6004710000003");
                Respond(page);
                Respond("2900B060110111FE0703D6020110010003");
                Respond("2900B060110111FE0A03D6020D1001AABB000114");
                if(conflict) Respond(late);
                await vm.Pending;
                layout();
                if(!conflict) Check(vm.Status=="已响应" && report.Text.Contains("版本 20（1.4）"),"正常应用版本实窗对照");
            }
            Check(vm.Status=="请求被拒绝" && detail.Text.Contains("PID 71 第 3 项冲突") &&
                report.Text.Contains(page) && report.Text.Contains(late) && !report.Text.Contains("版本 20") &&
                !report.Text.Contains("应用厂家 "), "反证覆盖旧版本，展示冲突位置与原文");
            report.ScrollToEnd();
            layout();
            Snapshot(view,"M12-F07");
            try
            {
                click(view,"ObservationExport");
                string saved=System.IO.File.ReadAllText(file);
                Check(saved==vm.Report && saved.Contains(page) && saved.Contains(late) &&
                    saved.Contains("请求被拒绝") && !saved.Contains("版本 20"),"F07 导出仅含拒绝证据");
            }
            finally { System.IO.File.Delete(file); }
            click(view,"ObserveButton");
            Check(report.Text=="" && detail.Text=="" && !export.IsEnabled,"F07 重开不可导出旧证据");
            click(view,"StopObservation");
            await vm.Pending;
            layout();
            Check(vm.Status=="用户取消" && !report.Text.Contains("版本 20") && !report.Text.Contains(late)
                && live.Tx==0,"F07 取消隔离和零业务发送");
            Console.WriteLine("通过  M12-F07 WPF 正常版本、重叠冲突、双报文、导出、重新预览和取消");
        }
        finally { view.Close(); }
    }
}
