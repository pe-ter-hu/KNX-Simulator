using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Offline;
using System.Windows.Controls;
using System.Windows.Threading;
using Knx.Desktop;
using Knx.ViewModels;

internal static partial class Program
{
    [STAThread]
    private static int Main()
    {
        // 使用真实入口、应用资源、窗口和 Dispatcher。切换测试用确认回调，不触发模态弹窗。
        var app = new App();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            e.Handled = true;
            app.Shutdown(1);
        };
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.Dispatcher.InvokeAsync(async () =>
        {
            int code = 1;
            try
            {
                await VerifyAsync((MainWindow)app.MainWindow);
                Console.WriteLine("通过  WPF 窗口、页签、双表、冻结选择、列绑定和会话结束");
                code = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { app.Shutdown(code); }
        }, DispatcherPriority.ApplicationIdle);
        return app.Run();
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    private static async Task VerifyAsync(MainWindow window)
    {
        void Layout()
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            window.UpdateLayout();
        }
        void Click(FrameworkElement owner, string name)
        {
            var button = (Button)owner.FindName(name);
            Check(button.IsVisible && button.IsEnabled && button.Command != null, name);
            button.Command!.Execute(button.CommandParameter);
            Layout();
        }
        Check(window.DataContext is ShellViewModel, "启动装配");
        // 托管桌面可能小于目标窗口，前两张按宽布局，最后一张按窄布局。
        window.MinWidth = 1560;
        window.Width = 1560;
        window.Height = 850;
        var workspace = new OfflineWorkspace(new SampleSource());
        bool accept = true;
        var vm = new ShellViewModel(workspace, _ => accept);
        window.DataContext = vm;
        Layout();
        var tabs = (TabControl)window.FindName("Tabs");
        var group = (MonitorView)window.FindName("GroupPage");
        var bus = (MonitorView)window.FindName("BusPage");
        var g = (DataGrid)group.FindName("Records");
        var b = (DataGrid)bus.FindName("Records");
        Check(window.IsVisible && group.IsVisible && !bus.IsVisible, "启动页");
        Check(g.Columns.Count == 13 && b.Columns.Count == 11, "列生成");
        Click(window, "LoadButton");
        Click(group, "RecordButton");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
        Layout();
        Check(bus.IsVisible && !group.IsVisible && !vm.Exclusive, "切换页签");
        Click(bus, "RecordButton");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 0);
        Layout();
        for (int i = 0; i < 3; i++) Click(window, "StepButton");
        Check(g.Items.Count == 3 && b.Items.Count == 3, "两页数据绑定");
        g.SelectedIndex = 1;
        Layout();
        Check(vm.Group.Selected?.Sequence == 2, "用户选择回写");
        Click(group, "PauseButton");
        Click(window, "FillButton");
        Check(g.Items.Count == 3 && vm.Group.Count == 12 && b.Items.Count == 16, "暂停显示继续追加");
        Click(group, "PauseButton");
        Console.WriteLine($"恢复后行数 {g.Items.Count}，选中下标 {g.SelectedIndex}，捕获序号 {vm.Group.Selected?.Sequence}");
        Check(g.Items.Count == 12 && g.SelectedIndex == 1 && vm.Group.Selected?.Sequence == 2, "恢复选择");
        Check(g.ItemContainerGenerator.ContainerFromIndex(1) is DataGridRow, "生成可见行");
        vm.Group.Columns[0].Shown = false;
        Layout();
        Check(g.Columns[0].Visibility == Visibility.Collapsed && b.Columns[0].Visibility == Visibility.Visible, "独立列");
        vm.Group.ShowAll.Execute(null);
        Layout();
        Check(g.Columns[0].Visibility == Visibility.Visible, "列恢复");
        g.SelectedIndex = 4;
        Layout();
        Check(vm.Group.Selected?.Value == "100%", "L05 解释值");
        Snapshot(window, "L05");
        vm.ActiveTab = 1;
        Layout();
        b.SelectedIndex = 14;
        b.ScrollIntoView(b.Items[14]);
        Layout();
        Check(bus.IsVisible && vm.Bus.Selected?.Repeat == "否（受限）", "L15 受限字段");
        Snapshot(window, "L15");
        vm.ActiveTab = 0;
        Layout();
        Check(g.SelectedIndex == 4 && b.SelectedIndex == 14, "切页保留选择");
        var address = (TextBox)group.FindName("AddressFilter");
        address.SetCurrentValue(TextBox.TextProperty, "1/2/3");
        Layout();
        Check(g.Items.Count == 6 && b.Items.Count == 16 && vm.Group.Selected == null, "地址筛选与选择清空");
        vm.Group.Reset.Execute(null);
        Layout();
        Check(g.Items.Count == 12 && address.Text == "", "清除筛选");
        vm.End.Execute(null);
        Layout();
        Check(!vm.Step.CanExecute(null) && g.Items.Count == 12, "结束会话保留记录");
        vm.SourceIndex = 1;
        Click(window, "LoadButton");
        Check(vm.Exclusive && bus.IsVisible && !vm.Group.Record.CanExecute(null), "R 模拟独占");
        Click(bus, "RecordButton");
        Click(window, "FillButton");
        b.SelectedIndex = 2;
        window.MinWidth = 960;
        window.Width = 1024;
        window.Height = 680;
        Layout();
        Check(b.Items.Count == 4 && g.Items.Count == 0 && vm.Bus.Selected?.Reason == "校验错误", "R03 诊断");
        Snapshot(window, "R03");

        void CheckOffline()
        {
            foreach (string name in new[] { "ReadButton", "WriteButton" })
            {
                var button = (Button)group.FindName(name);
                Check(!button.IsEnabled && button.Command == null, name + " 不可发送");
            }
            Check(vm.State.Contains("禁止发送"), "离线状态");
        }
        CheckOffline();
        Click(window, "ExitButton");
        Check(workspace.Current == null, "直接 R 退出回到未连接");
        vm.IncludeIndex = true;
        Click(window, "LoadButton");
        var firstLink = workspace.Current;
        Click(group, "RecordButton");
        vm.ActiveTab = 1;
        Layout();
        Click(bus, "RecordButton");
        var keyword = (TextBox)bus.FindName("KeywordFilter");
        keyword.SetCurrentValue(TextBox.TextProperty, "5.001");
        Layout();
        Check(vm.Bus.Keyword == "5.001" && keyword.ToolTip.ToString()!.Contains("群组页手选"), "总线搜索口径");
        vm.ActiveTab = 0;
        Layout();
        Click(window, "StepButton");
        g.SelectedIndex = 0;
        Layout();
        Click(group, "ManualDptButton");
        Check(vm.Group.Selected?.Dpt == "5.001", "群组手选生效");
        Click(window, "FillButton");
        CheckOffline();
        void CheckHits()
        {
            var hits = b.Items.Cast<RowViewModel>().Select(x => x.Record.Capture.Input.InputId);
            Check(string.Join(" ", hits) == "L05 L08 L09", "总线关键字命中");
        }
        CheckHits();
        Click(group, "ResetDptButton");
        Check(vm.Group.Selected?.Dpt == "1.001", "群组撤销手选");
        CheckHits();
        Console.WriteLine("M2-F01 手选及撤销后总线控件均命中 L05 L08 L09");

        vm.SourceIndex = 1;
        accept = false;
        Click(window, "LoadButton");
        Check(firstLink == workspace.Current && g.Items.Count == 12, "取消切换保留 L");
        accept = true;
        vm.SourceIndex = 1;
        vm.IncludeIndex = false;
        Click(window, "LoadButton");
        CheckOffline();
        var firstRaw = workspace.Current;
        Click(bus, "RecordButton");
        Click(window, "StepButton");
        accept = false;
        Click(window, "ExitButton");
        Check(firstRaw == workspace.Current && b.Items.Count == 1, "取消退出保留 R");
        accept = true;
        Click(window, "LoadButton");
        CheckOffline();
        Check(firstRaw != workspace.Current && vm.Exclusive && b.Items.Count == 0, "R 重新载入");
        Click(bus, "RecordButton");
        Click(window, "FillButton");
        Check(b.Items.Count == 4 && g.Items.Count == 0, "重新载入 R 后仅总线记录");
        Click(window, "ExitButton");
        CheckOffline();
        Check(!vm.Exclusive && workspace.Current != null && firstLink != workspace.Current &&
            group.IsVisible && vm.IncludeIndex && workspace.WithIndex && workspace.Remaining == 16 &&
            workspace.Received == 0 && !vm.Group.Recording && !vm.Bus.Recording, "恢复新的 L 及原索引设置");
        Click(window, "EndButton");
        CheckOffline();
        Check(workspace.Current == null && !vm.Step.CanExecute(null), "结束后不能推进");
        Console.WriteLine("M2-F02 直接退出、取消、L → R → R → 新 L、结束会话与禁发控件通过");
        var provider = new TestLinks();
        var live = new ShellViewModel(new OfflineWorkspace(new SampleSource()), _ => true, provider);
        window.DataContext = live;
        Layout();
        var picker = (ComboBox)window.FindName("SourcePicker");
        picker.SetCurrentValue(ComboBox.SelectedIndexProperty, 3);
        Layout();
        Check(live.Remote == "224.0.23.12" && live.UdpPort == "3671" && provider.Stream == null, "选口不连线");
        Click(window, "RefreshPortsButton");
        var devices = (ComboBox)window.FindName("DevicePicker");
        devices.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
        Layout();
        Check(live.SelectedPort?.Id == "loop", "只采用明确选择的网卡");
        Click(window, "LoadButton");
        var recoveryClock=System.Diagnostics.Stopwatch.StartNew();
        var changes=new List<string>();
        string? last=null;
        long lastTick=0,maxGap=0;
        void SampleRecovery()
        {
            long now=recoveryClock.ElapsedMilliseconds;
            maxGap=Math.Max(maxGap,now-lastTick);
            lastTick=now;
            string state=$"流 {provider.Stream?.Session.SessionId} · 释放 {provider.Released} · {live.State} · "+
                $"调度 {window.Dispatcher.CheckAccess()} · 总线命令 {live.Bus.Record.CanExecute(null)} · "+
                $"按钮 {((Button)bus.FindName("RecordButton")).IsEnabled} · 记录 {live.Group.Recording}/{live.Bus.Recording}";
            if(last!=state) changes.Add($"{now}ms {state}");
            last=state;
        }
        async Task WaitForAsync(Func<bool> condition, string description)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool watch=description=="新会话就绪";
            try
            {
                if(watch) SampleRecovery();
                while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(5))
                {
                    await Task.Delay(10);
                    Layout();
                    if(watch) SampleRecovery();
                }
                Check(condition(), description);
            }
            finally
            {
                if(watch)
                {
                    SampleRecovery();
                    foreach(string change in changes) Console.WriteLine("M12-S01 "+change);
                    Console.WriteLine($"M12-S01 就绪等待 {clock.ElapsedMilliseconds}ms · 最大采样间隔 {maxGap}ms · {live.SessionInfo}");
                }
            }
        }
        await WaitForAsync(() => live.State.Contains("在线就绪") && live.Group.Record.CanExecute(null), "模拟接口就绪");
        live.RefreshLive();
        Layout();
        Click(group, "RecordButton");
        provider.Stream!.Deliver(Arrival.Now(), Direction.RX, RawFormat.KnxNetIp,
            Convert.FromHexString("0610053000112900BCE011010A03010081"), 6, 11);
        await WaitForAsync(() => g.Items.Count == 1, "合并刷新在线行");
        Check(b.Items.Count == 0 && live.Group.Rows[0].Target == "1/2/3", "独立监视");
        Snapshot(window, "M3-Link");

        // 首次释放由测试控制，让窗口稳定停留在连接中断阶段。
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
        Layout();
        Click(bus, "RecordButton");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 0);
        Layout();
        var groupState = (TextBlock)group.FindName("RecordState");
        var busState = (TextBlock)bus.FindName("RecordState");
        var old = provider.Stream;
        SampleRecovery();
        provider.Interrupt.SetResult();
        await WaitForAsync(() => groupState.Text.Contains("连接中断") && groupState.Text.Contains("记录已开启"),
            "中断时显示真实群组记录意图");
        Click(group, "RecordButton");
        Check(groupState.Text.Contains("已停止") && !((Button)group.FindName("RecordButton")).IsEnabled &&
            live.Bus.Recording, "中断时仅停止群组，禁止重新开启");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
        Layout();
        SampleRecovery();
        provider.Release.SetResult();
        await WaitForAsync(() => busState.Text.Contains("恢复中") && busState.Text.Contains("记录已开启"),
            "恢复时显示真实总线记录意图");
        Click(bus, "RecordButton");
        Check(busState.Text.Contains("已停止") && !((Button)bus.FindName("RecordButton")).IsEnabled,
            "恢复时可停止总线，禁止重新开启");
        lastTick=recoveryClock.ElapsedMilliseconds; maxGap=0;
        await WaitForAsync(() => provider.Stream != old && live.State.Contains("在线就绪") &&
            ((Button)bus.FindName("RecordButton")).IsEnabled, "新会话就绪");
        Check(!live.Group.Recording && !live.Bus.Recording, "两页停止意图保留");
        Click(bus, "RecordButton");
        provider.Stream!.Deliver(Direction.RX, RawFormat.KnxNetIp,
            Convert.FromHexString("0610053000112900BCE011010A03010081"), 6, 11);
        await WaitForAsync(() => b.Items.Count == 1, "仅总线重新开始后追加");
        Check(g.Items.Count == 1 && live.SessionInfo.Contains(old!.Session.SessionId.ToString()), "群组未补录，显示上次会话");
        Console.WriteLine("通过  M3-F02 WPF 中断期停止群组、恢复期停止总线、复连后仅总线重新开始");
        Click(window, "EndButton");
        // 让 Dispatcher 有机会执行切换命令的后续回调，不能在 UI 线程轮询等待。
        await live.Pending.WaitAsync(TimeSpan.FromSeconds(5));
        Layout();
        Check(provider.Released && g.Items.Count == 1 && live.State.Contains("未连接"), "释放并保留记录");
        Console.WriteLine("通过  M3 WPF 模拟选口、连接、接收、独立记录、断开");
        await VerifyGroupAsync(window, group, bus, g, b, Layout, Click, WaitForAsync);
        await VerifyConfirmationsAsync(window, group, bus, g, b, Layout, Click);
        await VerifyBusAsync(window, group, bus, b, Layout, Click, WaitForAsync);
        await VerifyProjectAsync(window, group, bus, g, b, Layout, Click);
        await VerifyEngineering(window, Layout, Click);
        await VerifyParameters(window,Layout,Click);
        await VerifyDiagnostics(window,Layout,Click);
        await VerifyObservation(window,Layout,Click);
        await VerifyProgramming(window,Layout,Click);
        await VerifySimulation(window,Layout,Click);
        await VerifyLinkage(window,Layout,Click);
        window.Close();
    }

    private sealed class TestLinks : ILinkProvider, ILinkAdapter
    {
        public LinkStream? Stream;
        public bool Released;
        public TaskCompletionSource Interrupt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("loop", "模拟网卡")];
        public ILinkAdapter Create(LinkOptions options)
        {
            Check(options == new LinkOptions(Transport.Routing, "loop", "224.0.23.12"), "路由配置");
            return this;
        }
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) =>
            Task.FromResult(new LinkProfile("模拟路由", Capabilities.ForSample(Mode.Link) with
                { Management=ManagementProfile.Passive("模拟路由",0x11fe,"实窗替身",true) }, "仅验证控件，未打开物理接口"));
        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            bool first = Stream == null;
            Stream = stream;
            Released = false;
            return first ? Interrupt.Task.WaitAsync(token) : Task.Delay(Timeout.Infinite, token);
        }
        public Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token) =>
            throw new InvalidOperationException("不应调用发送");
        public async ValueTask DisposeAsync()
        {
            if (Interrupt.Task.IsCompleted) await Release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Released = true;
        }
    }

    // 仅渲染本程序的合成样例区，不采集桌面、其他窗口或系统通知。
    private static void Snapshot(Window window, string id)
    {
        var view = (FrameworkElement)window.Content;
        int width = (int)Math.Ceiling(view.ActualWidth);
        int height = (int)Math.Ceiling(view.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = Directory.CreateDirectory(Path.Combine("artifacts", "m2")).FullName;
        using var file = File.Create(Path.Combine(path, id + ".png"));
        encoder.Save(file);
        Console.WriteLine($"{id} 视图渲染 {width} × {height}");
    }
}
