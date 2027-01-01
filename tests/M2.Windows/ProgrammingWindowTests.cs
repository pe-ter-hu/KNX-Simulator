using System.IO;
using System.Windows;
using System.Windows.Controls;
using Knx.Application;
using Knx.Desktop;
using Knx.Offline;
using Knx.Projects;
using Knx.ViewModels;

internal static partial class Program
{
    private sealed class PlainWindowClock : TimeProvider { }

    private sealed class WindowClock : TimeProvider, IProgrammingTimestamp
    {
        public long Now;
        public Action? Sampling;
        public ref readonly long Timestamp => ref Now;
        public override long GetTimestamp() { Sampling?.Invoke(); return Now; }
        public override long TimestampFrequency=>1000;
    }

    private sealed class ArchiveListener(Action callback,string point="移名前") : System.Diagnostics.TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (message=="M13 "+point) callback();
        }
    }

    private static async Task VerifyProgramming(MainWindow main,Action layout,Action<FrameworkElement,string> click)
    {
        var root=Directory.CreateTempSubdirectory();
        var workspace=new OfflineWorkspace(new SampleSource());
        var shell=new ShellViewModel(workspace,_=>true);
        var editor=workspace.Projects.Editor;
        string file=Path.Combine(root.FullName,"目标.knxwork"), package=Path.Combine(root.FullName,"演练.knxprod");
        string report=Path.Combine(root.FullName,"报告.txt");
        editor.Create("照明演练");
        Guid Add(Kind kind,Guid parent=default,string dpt="")
        {
            var node=new Node(Guid.NewGuid(),kind,kind==Kind.设备?"门厅开关":kind.ToString(),parent,1,Dpt:dpt);
            editor.Apply(editor.Add(node),true);
            return node.Id;
        }
        var device=Add(Kind.设备,Add(Kind.线路,Add(Kind.区域)));
        var group=Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),"1.001");
        editor.Save(file);
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml()));
        var db=ProductLibrary.Open(root.FullName);
        db=db.Commit(db.PreviewImport(package),true);
        var snapshot=editor.Current!;
        db=db.Commit(db.PreviewBind(snapshot,device,db.Entries.Single()),true,snapshot);
        var draft=DeviceDraft.Open(snapshot,snapshot.Get(device),db,package)
            .Set("S","37").Associate("APP_O-1",snapshot.Get(group),true);
        editor.Apply(editor.Configure(draft),true);
        editor.Save(confirmUpgrade:true);
        byte[] original=File.ReadAllBytes(file);
        editor.Close();
        main.DataContext=shell;
        var parent=new EngineeringWindow(shell){Owner=main};
        try
        {
            parent.Show();
            shell.Manager.Pick=_=>file;
            click(parent,"OpenFile");
            await shell.Manager.Pending.WaitAsync(TimeSpan.FromSeconds(20));
            ((ListBox)parent.FindName("ObjectList")).SelectedItem=shell.Manager.Rows.Single(x=>x.Id==device);
            layout();
            var entry=(Button)parent.FindName("ProgramDevice");
            Check(entry.IsVisible && entry.IsEnabled,"设备编程入口");
            // 打开真实入口检查选中目标，不选择产品文件，不接触本机产品目录。
            var inspectEntry=parent.Dispatcher.InvokeAsync(()=>
            {
                var actual=parent.OwnedWindows.OfType<ProgrammingWindow>().Single();
                try
                {
                    Check(actual.IsVisible && actual.DataContext is ProgrammingViewModel m &&
                        m.Device.Id==device && !m.Queued && !m.Ready,"实际入口目标一致，缺省无许可");
                }
                finally { actual.Close(); }
            },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await inspectEntry;
            foreach (string scenario in new[]{"普通时钟","撤权","时限","正常","恢复"})
            {
                bool recovery=scenario=="恢复",expire=false,permitted=true;
                var clock=new WindowClock();
                bool Allowed() { if(expire) clock.Now=60000; return permitted; }
                string isolated=Path.Combine(root.FullName,scenario);
                var vm=scenario is "时限" or "撤权" or "普通时钟"
                    ? new ProgrammingViewModel(new ProgrammingQueue(workspace,root.FullName,isolated,Allowed,
                        scenario=="普通时钟"?new PlainWindowClock():clock),editor.Current!,device)
                    : shell.Programming(root.FullName,root.FullName);
                var window=new ProgrammingWindow(vm){Owner=parent};
                try
                {
                    window.Show();
                    vm.Pick=()=>package;
                    vm.Save=()=>report;
                    var evidence=(TextBox)window.FindName("Evidence");
                    async Task Press(string name)
                    {
                        click(window,name);
                        await vm.Pending.WaitAsync(TimeSpan.FromSeconds(20));
                        layout();
                        window.UpdateLayout();
                    }
                    async Task Approve(bool confirm)
                    {
                        string expected=vm.Report;
                        var inspect=window.Dispatcher.InvokeAsync(()=>
                        {
                            var dialog=window.OwnedWindows.Cast<Window>().Single();
                            try
                            {
                                var panel=(DockPanel)dialog.Content;
                                var notice=panel.Children.OfType<TextBox>().Single();
                                var buttons=panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
                                Check(dialog.Title=="仅授权本机离线演练" && notice.IsReadOnly && notice.Text==expected &&
                                    notice.Text.Contains("仅离线") && notice.Text.Contains("1.1.1") &&
                                    buttons.Single(b=>b.IsDefault).IsCancel,"离线授权完整展示，默认取消");
                                var accept=buttons.Single(b=>!b.IsCancel);
                                Check(accept.IsEnabled && accept.Content.Equals("授权本次离线任务入队"),"离线授权范围");
                                if (!confirm) Snapshot(dialog,"M13-Authorization");
                                else accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            }
                            finally { if (dialog.IsVisible) dialog.Close(); }
                        },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        await Press("Approve");
                        await inspect;
                    }
                    layout();
                    await Press("Preview");
                    if (scenario=="普通时钟")
                    {
                        Check(!vm.Ready && !vm.Queued && vm.Percent==0 && vm.Status.Contains("稳定计数") &&
                            evidence.Text.Contains("未授权、未交付") && !Directory.Exists(isolated),vm.Report);
                        Snapshot(window,"M13-ClockRejected");
                        string rejectedClock=Path.Combine(root.FullName,"时钟拒绝.txt");
                        vm.Save=()=>rejectedClock;
                        await Press("Export");
                        Check(File.ReadAllText(rejectedClock)==vm.Report,"时钟拒绝导出");
                        Console.WriteLine("M13-F04 WPF 普通时钟预览拒绝、无事务及导出通过");
                        continue;
                    }
                    if (scenario=="撤权")
                    {
                        var folder=Path.Combine(isolated,"Programming-Sim");
                        int samples=0;
                        clock.Sampling=()=>
                        {
                            if (Directory.Exists(folder) && Directory.GetFiles(folder,"*.state.*.tmp").Length==1 &&
                                ++samples==2) permitted=false;
                        };
                        await Approve(true);
                        await Press("StartQueue");
                        Check(!permitted && vm.Percent==0 && vm.Status.Contains("失败") && !vm.Ready && !vm.Queued &&
                            evidence.Text.Contains("未交付") && !vm.Report.Contains("已发送") && !vm.Report.Contains("100%") &&
                            Directory.GetFiles(folder,"*.not-sent").Length==1 &&
                            new[]{"*.pending","*.verified","*.state","*.tmp","*.after.json","*.read"}
                                .All(pattern=>Directory.GetFiles(folder,pattern).Length==0),vm.Report);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-DeliveryRevoked");
                        string revoked=Path.Combine(isolated,"撤权.txt");
                        vm.Save=()=>revoked;
                        await Press("Export");
                        Check(File.ReadAllText(revoked)==vm.Report,"撤权未交付导出");
                        Console.WriteLine("M13-F06 WPF 交付前撤权、未交付归档、无替身及导出通过");
                        continue;
                    }
                    if (scenario=="时限")
                    {
                        await Approve(true);
                        using var timeout=new ArchiveListener(()=>expire=true);
                        System.Diagnostics.Trace.Listeners.Add(timeout);
                        try { await Press("StartQueue"); }
                        finally { System.Diagnostics.Trace.Listeners.Remove(timeout); }
                        var folder=Path.Combine(isolated,"Programming-Sim");
                        Check(clock.Now==60000 && vm.Percent==0 && vm.Status.Contains("未决") &&
                            evidence.Text.Contains("许可已过期") && !vm.Report.Contains("100%") && !vm.Report.Contains("最终成功") &&
                            Directory.GetFiles(folder,"*.verified").Length==0 && Directory.GetFiles(folder,"*.pending").Length==1 &&
                            Directory.GetFiles(folder,"*.after.json").Length==1,vm.Report);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-ArchiveExpired");
                        string expired=Path.Combine(isolated,"到期.txt");
                        vm.Save=()=>expired;
                        await Press("Export");
                        Check(File.ReadAllText(expired)==vm.Report,"归档到期导出");
                        Console.WriteLine("M13-F04 WPF 许可内到期、保留未决与原件、导出通过");
                        continue;
                    }
                    if (!recovery)
                    {
                        Check(vm.Ready && evidence.Text.Contains("参数 S / L = 37") && evidence.Text.Contains("1/1/1"),vm.Status);
                        Snapshot(window,"M13-Plan");
                        await Approve(false);
                        Check(!vm.Ready && !vm.Queued && vm.Status.Contains("未确认"),vm.Status);
                        await Press("Preview");
                        await Approve(true);
                        Check(vm.Queued && !vm.Ready && vm.Waiting.Length==1,vm.Status);
                        Check(vm.Waiting[0].Contains("1.1.1 · 完整 · 正常") && vm.Device.Label.Contains("门厅开关"),"目标与范围");
                        await Press("CancelQueue");
                        Check(!vm.Queued && vm.Waiting.Length==0,vm.Status);
                        await Press("Preview");
                        await Approve(true);
                        await Press("StartQueue");
                        Check(vm.Percent==100 && evidence.Text.Contains("最终成功") && evidence.Text.Contains("回读验证"),vm.Report);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-Verified");
                        await Press("Export");
                        Check(File.ReadAllText(report).EndsWith(vm.Report,StringComparison.Ordinal),vm.Status);
                        ((ComboBox)window.FindName("Trial")).SelectedItem=ProgramTrial.确认后断线;
                        layout();
                        await Press("Preview");
                        await Approve(true);
                        await Press("StartQueue");
                        Check(vm.Status.Contains("未决") && vm.Percent!=100 && evidence.Text.Contains("结果未知"),vm.Status);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-Pending");
                    }
                    else
                    {
                        Check(!vm.Queued && !vm.Ready && vm.Status.Contains("未决"),vm.Status);
                        ((ComboBox)window.FindName("Scope")).SelectedItem=ProgramScope.只读恢复;
                        layout();
                        await Press("Preview");
                        await Approve(true);
                        await Press("StartQueue");
                        Check(vm.Percent==100 && evidence.Text.Contains("只读恢复") && !evidence.Text.Contains("已发送"),vm.Report);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-Recovery");
                        var store=Path.Combine(root.FullName,"Programming-Sim");
                        var state=Directory.GetFiles(store,"*.state").Single();
                        var saved=File.ReadAllBytes(state);
                        ((ComboBox)window.FindName("Scope")).SelectedItem=ProgramScope.仅参数;
                        layout();
                        await Press("Preview");
                        await Approve(true);
                        var source=File.ReadAllBytes(package);
                        File.AppendAllText(package,"!");
                        await Press("StartQueue");
                        Check(vm.Status.Contains("失败") && vm.Percent==0 && vm.Report.Contains("原包") &&
                            !vm.Report.Contains("已发送") && File.ReadAllBytes(state).SequenceEqual(saved),vm.Report);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-DeliveryBlocked");
                        File.WriteAllBytes(package,source);
                        // 经实际窗口执行。归档回调由工作线程进入，在 Dispatcher 上重开工程或点击取消。
                        int verified=Directory.GetFiles(store,"*.verified").Length;
                        foreach(bool cancel in new[]{false,true})
                        {
                            ((ComboBox)window.FindName("Scope")).SelectedItem=cancel?ProgramScope.只读恢复:ProgramScope.完整;
                            layout();
                            await Press("Preview");
                            await Approve(true);
                            bool hit=false;
                            using var listener=new ArchiveListener(()=>
                            {
                                window.Dispatcher.InvokeAsync(()=>
                                {
                                    if(cancel) click(window,"CancelQueue");
                                    else editor.Open(file);
                                    hit=true;
                                }).Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                            });
                            System.Diagnostics.Trace.Listeners.Add(listener);
                            try {await Press("StartQueue");}
                            finally {System.Diagnostics.Trace.Listeners.Remove(listener);}
                            Check(hit && vm.Status.Contains("未决") && vm.Percent==0 && !vm.Ready && !vm.Queued &&
                                evidence.Text.Contains("结果未知") && !vm.Report.Contains("最终成功") && !vm.Report.Contains("100%") &&
                                vm.Report.Contains(cancel?"执行已取消":"变化") &&
                                Directory.GetFiles(store,"*.verified").Length==verified &&
                                Directory.GetFiles(store,"*.pending").Length==1,vm.Report);
                            if(cancel) Check(!vm.Report.Contains("已发送") && File.ReadAllBytes(state).SequenceEqual(saved),"恢复无重写");
                            else saved=File.ReadAllBytes(state);
                            evidence.ScrollToEnd();
                            layout();
                            Snapshot(window,cancel?"M13-ArchiveCancel":"M13-ArchiveChanged");
                            var rejected=Path.Combine(root.FullName,cancel?"取消归档.txt":"归档上下文变化.txt");
                            vm.Save=()=>rejected;
                            await Press("Export");
                            Check(File.ReadAllText(rejected).EndsWith(vm.Report,StringComparison.Ordinal),"未决报告逐字一致");
                        }
                        await Press("Preview");
                        await Approve(true);
                        await Press("StartQueue");
                        Check(vm.Percent==100 && !vm.Report.Contains("已发送") &&
                            File.ReadAllBytes(state).SequenceEqual(saved) && Directory.GetFiles(store,"*.verified").Length==verified+1,
                            "重新授权只读恢复成功");
                        Console.WriteLine("M13-F03 WPF 归档时重开、人工恢复取消、未决导出、再次只读核验通过");
                        ((ComboBox)window.FindName("Scope")).SelectedItem=ProgramScope.仅参数;
                        layout();
                        await Press("Preview");
                        await Approve(true);
                        using var fault=new ArchiveListener(()=>throw new IOException("合成跟踪故障"),"归档后");
                        System.Diagnostics.Trace.Listeners.Add(fault);
                        try { await Press("StartQueue"); }
                        finally { System.Diagnostics.Trace.Listeners.Remove(fault); }
                        Check(vm.Percent==100 && vm.Status.Contains("最终成功") && !vm.Status.Contains("未决") &&
                            evidence.Text.Contains("警告") && evidence.Text.Contains("归档已生效") &&
                            Directory.GetFiles(store,"*.verified").Length==verified+2 &&
                            Directory.GetFiles(store,"*.pending").Length==0,vm.Report);
                        saved=File.ReadAllBytes(state);
                        evidence.ScrollToEnd();
                        layout();
                        Snapshot(window,"M13-ArchiveWarning");
                        var warning=Path.Combine(root.FullName,"成功与警告.txt");
                        vm.Save=()=>warning;
                        await Press("Export");
                        Check(File.ReadAllText(warning).EndsWith(vm.Report,StringComparison.Ordinal),"归档后警告导出");
                        Console.WriteLine("M13-F05 WPF 部分演练归档后跟踪异常、成功与警告导出通过");
                        var read=Directory.GetFiles(store,"*.read").First();
                        File.Delete(read);
                        File.Delete(read[..^5]+".after.json");
                        await Press("Preview");
                        Check(!vm.Ready && !vm.Queued && vm.Percent==0 && vm.Status.Contains("回读证据") &&
                            evidence.Text.Contains("预检拒绝") && vm.CanExport,vm.Status);
                        Snapshot(window,"M13-EvidenceBlocked");
                        string blocked=Path.Combine(root.FullName,"异常记录.txt");
                        vm.Save=()=>blocked;
                        await Press("Export");
                        var text=File.ReadAllText(blocked);
                        Check(text.Contains("原包已变化") && text.EndsWith(vm.Report,StringComparison.Ordinal) &&
                            File.ReadAllBytes(state).SequenceEqual(saved),"异常导出及禁止覆盖");
                        Console.WriteLine("M13 第二轮 WPF 原包变化拒绝、整对缺失阻断、两类异常导出和替身保持通过");
                    }
                }
                finally { window.Close(); }
            }
            Check(!editor.Dirty && File.ReadAllBytes(file).SequenceEqual(original) && workspace.Tx==0,"正式工程不变、实发为零");
            Console.WriteLine("M13 WPF 预检、拒绝、队列取消、核验、导出、断线未决、重开只读恢复和零发送通过");
        }
        finally { parent.Close(); root.Delete(true); }
    }
}
