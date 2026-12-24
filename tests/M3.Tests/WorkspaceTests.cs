using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.Usb;
using Knx.ViewModels;

namespace M3.Tests;

internal static partial class Program
{
    private static async Task Desktop()
    {
        var device = new Hid();
        var factory = new Factory(() => new UsbAdapter(device));
        var offline = new OfflineWorkspace(new SampleSource());
        bool accept = true;
        var vm = new ShellViewModel(offline, _ => accept, factory);
        vm.Load.Execute(null);
        vm.Group.Record.Execute(null);
        vm.Fill.Execute(null);
        Check(vm.Group.Count == 12 && factory.Opens == 0);
        void ChooseUsb()
        {
            vm.SourceIndex = 4;
            vm.RefreshPorts.Execute(null);
            vm.SelectedPort = vm.Ports.Single();
            vm.Load.Execute(null);
        }
        accept = false;
        ChooseUsb();
        Check(vm.Group.Count == 12 && factory.Opens == 0);
        accept = true;
        ChooseUsb();
        await vm.Pending;
        await Until(() => vm.State.Contains("在线就绪"));
        vm.RefreshLive();
        Check(!vm.Step.CanExecute(null) && vm.Bus.Count == 0 && vm.Group.Count == 0 && !vm.Group.Recording);
        Check(offline.Current == null && !vm.Exclusive && vm.Bus.ViewLabel.Contains("链路视图"));
        vm.Bus.Record.Execute(null);
        vm.Group.Record.Execute(null);
        device.Receive(HidInd);
        await Until(() => vm.Group.Count == 1);
        vm.RefreshLive();
        Check(vm.Group.Rows.Single().Interface.Contains("USB") && !vm.Group.Rows[0].Trace.Contains("样例"));
        vm.Group.Selected = vm.Group.Rows.Single();
        vm.Group.Pause.Execute(null);
        device.Receive(HidInd);
        await Until(() => vm.Group.Count == 2);
        vm.RefreshLive();
        Check(vm.Group.Rows.Count == 1 && vm.Group.Selected?.Sequence == 1 && vm.Bus.Rows.Count == 2);
        vm.Bus.Record.Execute(null);
        device.Receive(HidInd);
        await Until(() => vm.Group.Count == 3);
        vm.Group.Pause.Execute(null);
        Check(vm.Group.Rows.Count == 3 && vm.Bus.Count == 2);
        vm.Group.Clear.Execute(null);
        Check(vm.Group.Recording && vm.Group.Count == 0 && vm.Bus.Count == 2);
        vm.SourceIndex = 1;
        vm.Load.Execute(null);
        await vm.Pending;
        Check(device.Released && device.Writes.Count == 4 && factory.Opens == 1);
        Check(vm.Exclusive && !vm.Group.Record.CanExecute(null));
        vm.Bus.Record.Execute(null);
        vm.Fill.Execute(null);
        Check(vm.Bus.Count == 4 && vm.Group.Count == 0);
        vm.ExitExclusive.Execute(null);
        Check(offline.Current == null && vm.State.Contains("禁止发送") && factory.Opens == 1);
        vm.Close();
    }

    private sealed class ManualLink(bool releaseFails = false) : ILinkAdapter
    {
        public LinkStream Stream = null!;
        public int Releases, Sends;
        public TaskCompletionSource Interrupted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) =>
            Task.FromResult(new LinkProfile("测试", Model.Capabilities, "仅模拟"));
        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            Stream = stream;
            return Interrupted.Task.WaitAsync(token);
        }
        public void Emit() => Stream.Deliver(Arrival.Now(), Direction.RX, RawFormat.cEMI, Ind, 0, Ind.Length);
        public Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
        {
            Check(request.Claim(Stream).SequenceEqual(Read));
            bool refused = false;
            try { request.Claim(Stream); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused);
            Sends++;
            return Task.FromResult(new SendResult(true, "模拟"));
        }
        public ValueTask DisposeAsync()
        {
            Releases++;
            if (releaseFails) throw new IOException("模拟清理失败");
            return ValueTask.CompletedTask;
        }
    }

    private static async Task Lifecycle()
    {
        var link = new ManualLink();
        var factory = new Factory(() => link);
        await using var w = new OnlineWorkspace(factory, UsbOptions, retryDelay: TimeSpan.FromMilliseconds(300));
        w.Connect();
        var s = await Ready(w);
        foreach (var invalid in new[] { s with { Origin = Origin.Replay }, s with { Origin = Origin.Offline },
            s with { Mode = Mode.BusMonitor }, s with { SessionId = Guid.NewGuid() }, s with { CapabilityRevision = 2 } })
            Check(!(await w.SendAsync(new(invalid, Service.组读, "1/2/3"))).Submitted);
        Check(!(await w.SendAsync(new(s, Service.组读, "0/0/0"))).Submitted && link.Sends == 0);
        Check((await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
        link.Interrupted.SetResult();
        await Until(() => w.Status.State == ConnectionState.恢复中);
        await Task.WhenAll(w.DisposeAsync().AsTask(), w.DisposeAsync().AsTask());
        link.Emit();
        await Task.Delay(350);
        Check(factory.Opens == 1 && link.Releases == 1 && link.Sends == 1 && w.Rx == 0 && w.Current == null);

        var broken = new ManualLink(true);
        var offline = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(offline, _ => true, new Factory(() => broken));
        shell.SourceIndex = 4;
        shell.RefreshPorts.Execute(null);
        shell.SelectedPort = shell.Ports.Single();
        shell.Load.Execute(null);
        await Until(() => shell.State.Contains("在线就绪"));
        shell.SourceIndex = 0;
        shell.Load.Execute(null);
        await shell.Pending;
        Check(offline.Current == null && shell.State.Contains("故障") && shell.Message.Contains("清理失败"));
        shell.Close();
    }

    private static async Task QueueLoss()
    {
        var link = new ManualLink();
        await using var w = new OnlineWorkspace(new Factory(() => link), UsbOptions, 2);
        w.Connect();
        await Ready(w);
        RecordBoth(w);
        // 有意暂停消费者，验证接收不会等待诊断或界面线程。
        w.Change(w.Bus, () => { for (int i = 0; i < 5; i++) link.Emit(); });
        await Until(() => w.Group.Count == 2);
        Check(w.Loss is [{ First: 3, Last: 5, Stage: "在线入队" }] && w.Dropped == 3);
        link.Emit();
        await Until(() => w.Group.Count == 3);
        Check(w.Group.Visible().Select(r => r.Capture.Sequence).SequenceEqual<ulong>([1, 2, 6]));
        Check(w.Rx == w.Parsed + w.Dropped && w.Bus.Count == 3 && w.Bus.Overwritten == 0);
    }
}
