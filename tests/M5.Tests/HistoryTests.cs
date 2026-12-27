using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task FileCase(Func<string, Task> test)
    {
        var dir = Directory.CreateTempSubdirectory();
        try { await test(Path.Combine(dir.FullName, "留存.knxbus")); }
        finally { dir.Delete(true); }
    }

    private static Task RoundTrip() => FileCase(async path =>
    {
        foreach (var mode in new[] { Mode.Link, Mode.BusMonitor })
        {
            var w = Samples(mode);
            var b = w.Bus;
            b.Pause();
            b.Filter = new() { ErrorsOnly = true };
            var all = b.BusSnapshot(false);
            var filtered = b.BusSnapshot(true);
            b.Clear();
            Check(await all.SaveAsync(path) == all.Retained.Count);
            var history = await BusHistory.OpenAsync(path);
            Check(history.Rows.Count == all.Retained.Count);
            foreach (var (a, r) in all.Retained.Zip(history.Rows))
            {
                Check(a.Capture.Session == r.Capture.Session && a.Capture.CapturedAt == r.Capture.CapturedAt &&
                    a.Capture.Key == r.Capture.Key && a.Capture.Input.Direction == r.Capture.Input.Direction &&
                    a.Capture.Input.Bytes.SequenceEqual(r.Capture.Input.Bytes) && r.Frame.Error == a.Frame.Error &&
                    r.PreviousGap == a.PreviousGap && r.Frame.T1 == a.Frame.T1 && r.Confirmation == a.Confirmation);
            }
            var play = new ReplayWorkspace(history);
            play.Record(MonitorKind.Bus, true);
            play.Start();
            Check(play.Advance(play.Current!, TimeSpan.FromSeconds(1)));
            Check(play.Bus.Visible().All(r => r.Capture.Session.Origin == Origin.Replay && r.Historical != null));
            await play.Bus.BusSnapshot(false).SaveAsync(path);
            Check((await BusHistory.OpenAsync(path)).Rows[0].Capture.Key == all.Retained[0].Capture.Key);
            Check(await filtered.SaveAsync(path) == (mode == Mode.Link ? 2 : 1));
            Check((await BusHistory.OpenAsync(path)).Rows.All(x => x.Abnormal));
        }
    });

    private static async Task Reject(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or OperationCanceledException) { return; }
        throw new Exception("应拒绝该操作");
    }

    private static Task InvalidFiles() => FileCase(async path =>
    {
        var w = Samples();
        var vm = new ShellViewModel(w, _ => true, chooseBus: _ => null, chooseHistory: () => path);
        vm.Bus.Update();
        var before = vm.Bus.Rows;
        vm.Bus.ExportAll.Execute(null);
        await vm.Bus.ExportTask;
        Check(vm.Bus.ExportStatus.Contains("取消"));
        var s = w.Bus.BusSnapshot(false);
        await s.SaveAsync(path);
        var bytes = File.ReadAllBytes(path);
        await Reject(() => s.SaveAsync(path + ".csv"));
        await Reject(() => s.SaveAsync(path, new CancellationToken(true)));
        await Reject(() => new MonitorBuffer(MonitorKind.Bus).BusSnapshot(false).SaveAsync(path));
        await Reject(() => s.SaveAsync(Path.Combine(path, "不存在.knxbus")));
        Check(bytes.SequenceEqual(File.ReadAllBytes(path)));
        var sensitive = s.Retained[0];
        var capture = sensitive.Capture with { Session = sensitive.Capture.Session with { Evidence = "密码=禁止保存" } };
        await Reject(() => new BusSnapshot(s.Taken, null, [sensitive with
            { Frame = sensitive.Frame with { Capture = capture } }]).SaveAsync(path));
        Check(bytes.SequenceEqual(File.ReadAllBytes(path)));
        byte[] version = [.. bytes], corrupt = [.. bytes];
        version[6] = 9;
        corrupt[42] ^= 1;
        foreach (var bad in new byte[][] { [], version, corrupt, bytes[..^5] })
        {
            File.WriteAllBytes(path, bad);
            vm.OpenHistory.Execute(null);
            await vm.Pending;
            Check(!vm.ShowPlayback && vm.Message.Contains("失败") && w.Bus.Count == 16 &&
                ReferenceEquals(vm.Bus.Rows, before) && w.Bus.Recording);
            if (bad == version) Check(vm.Message.Contains("版本"));
        }
        await vm.CloseAsync();
    });

    private static Task Timing() => FileCase(async path =>
    {
        await Samples().Bus.BusSnapshot(false).SaveAsync(path);
        var history = await BusHistory.OpenAsync(path);
        var w = new ReplayWorkspace(history);
        w.Record(MonitorKind.Bus, true);
        w.Record(MonitorKind.Group, true);
        var first = w.Current!;
        w.Start();
        Check(w.Advance(first, TimeSpan.Zero) && w.Received == 1);
        Check(!w.Advance(first, TimeSpan.FromMilliseconds(4), 4));
        w.Pause();
        Check(!w.Advance(first, TimeSpan.FromDays(2)));
        w.Resume();
        Check(w.Advance(first, TimeSpan.FromMilliseconds(1), 4) && w.Received == 2);
        Check(w.SetSampleDpt(w.Group.Visible()[0], "5.001"));
        w.Stop();
        Check(!w.Advance(first, TimeSpan.FromSeconds(1)) && w.Bus.Count == 2);
        w.Start();
        Check(!w.Advance(first, TimeSpan.FromSeconds(1)));
        Check(w.Advance(w.Current!, TimeSpan.FromSeconds(2)));
        Check(w.State == Playback.离线就绪 && w.Received == 16 && w.Tx == 1 && w.Rx == 15 &&
            w.Group.Visible()[0].Interpretation.Dpt == "1.001" && w.Group.Count == 12);
        Check(w.Bus.LinkedConfirmation(w.Group.Visible()[9])?.LinkResult == "链路肯定");
        w.End();
        Check(w.Current == null && !w.Bus.Recording);
    });

    private static Task NoSend() => FileCase(async path =>
    {
        var port = new Port();
        var shell = new ShellViewModel(new(new SampleSource()), _ => true, port, chooseHistory: () => path);
        shell.SourceIndex = 4;
        shell.RefreshPorts.Execute(null);
        shell.SelectedPort = shell.Ports.Single();
        shell.Load.Execute(null);
        await shell.Pending;
        await Until(() => shell.State.Contains("在线就绪"));
        shell.RefreshLive();
        var old = port.Stream;
        var oldRead = shell.Group.Editor.Read!;
        shell.Group.Editor.Target = "1/2/3";
        Check(oldRead.CanExecute(null));
        shell.Bus.Record.Execute(null);
        byte[] raw = Convert.FromHexString("FEFE2900BCE011010A03010081FF");
        old.Deliver(Direction.TX, RawFormat.KnxNetIp, raw, 2, 11);
        await Until(() => shell.Bus.Count == 1);
        shell.RefreshLive();
        var tx = shell.Bus.Rows.Single().Record;
        Check(tx.Frame.Kind == FrameKind.Request && tx.Capture.Session.Capabilities.GroupWrite == Support.Yes);
        await new BusSnapshot(DateTimeOffset.Now, null, [tx]).SaveAsync(path);
        shell.OpenHistory.Execute(null);
        await shell.Pending;
        Check(shell.ShowPlayback && !shell.Load.CanExecute(null) && port.Releases == 1);
        oldRead.Execute(null);
        old.Deliver(Direction.RX, RawFormat.cEMI, raw, 2, 11);
        shell.Bus.Record.Execute(null);
        shell.Play.Execute(null);
        shell.RefreshLive();
        var replay = shell.Bus.Rows.Single();
        var s = replay.Record.Capture.Session;
        Check(replay.Direction == "TX 历史" && replay.Record.Frame.Kind == FrameKind.Request &&
            replay.Record.Original.Session == old.Session && replay.Record.Original.Input.Bytes.SequenceEqual(raw) &&
            replay.Record.Capture.LinkOffset == 2 && s is { Origin: Origin.Replay, Capabilities.GroupWrite: Support.No });
        Check(SendPolicy.Validate(s, new(s, Service.组读, "1/2/3"), out _) != "");
        Check(shell.State.Contains("离线就绪") && shell.Group.Editor.Read == null && shell.Group.Editor.Write == null);
        await Samples(Mode.BusMonitor).Bus.BusSnapshot(false).SaveAsync(path);
        shell.OpenHistory.Execute(null);
        await shell.Pending;
        Check(shell.Bus.Rows.Count == 0 && !shell.Group.Record.CanExecute(null) && !shell.Load.CanExecute(null));
        shell.End.Execute(null);
        await shell.Pending;
        Check(!shell.ShowPlayback && port.Sends == 0 && port.Opens == 1);
        await shell.CloseAsync();
    });

    private static Task Association() => FileCase(async path =>
    {
        var w = Samples();
        var rows = w.Bus.Visible();
        var req = rows[10];
        Check(w.Bus.LinkedConfirmation(req) == rows[11]);
        await new BusSnapshot(DateTimeOffset.Now, null, [req, rows[11]]).SaveAsync(path);
        var r = new ReplayWorkspace(await BusHistory.OpenAsync(path));
        r.Record(MonitorKind.Bus, true);
        r.Record(MonitorKind.Group, true);
        r.Start();
        r.Advance(r.Current!, TimeSpan.FromMinutes(1));
        Check(r.Bus.LinkedConfirmation(r.Group.Visible()[0], out var state) == null && state == ConfirmationStatus.证据不足);
        // 筛掉第二条确认，即便保留序号完全连续，也不能把原有歧义变成唯一。
        var con2 = rows[11];
        var ambiguous = new MonitorBuffer(MonitorKind.Bus);
        ambiguous.SetRecording(true);
        ambiguous.Append(req.Frame with { Capture = req.Capture with { Sequence = 1 } }, req.Interpretation);
        ambiguous.Append(con2.Frame with { Capture = con2.Capture with { Sequence = 2 } }, con2.Interpretation);
        var extra = con2.Capture with { Sequence = 3, Input = con2.Capture.Input with
            { Bytes = con2.Capture.Input.Bytes.SetItem(2, 0xBD) } };
        ambiguous.Append(Knx.Core.FrameDecoder.Decode(extra), con2.Interpretation);
        Check(ambiguous.LinkedConfirmation(ambiguous.Visible()[0], out state) == null && state == ConfirmationStatus.多个确认);
        ambiguous.Filter = new(Keyword: "BC E0");
        Check(await ambiguous.BusSnapshot(true).SaveAsync(path) == 2);
        for (int i = 0; i < 2; i++)
        {
            var replay = new ReplayWorkspace(await BusHistory.OpenAsync(path));
            replay.Record(MonitorKind.Bus, true);
            replay.Start();
            replay.Advance(replay.Current!, TimeSpan.FromSeconds(1));
            Check(replay.Bus.LinkedConfirmation(replay.Bus.Visible()[0], out state) == null && state == ConfirmationStatus.证据不足);
            await replay.Bus.BusSnapshot(false).SaveAsync(path);
        }
        foreach (var direction in Enum.GetValues<Direction>())
        {
            var page = new MonitorBuffer(MonitorKind.Bus);
            page.SetRecording(true);
            var con = rows[11];
            page.Append(req.Frame with { Capture = req.Capture with { Sequence = 1 } }, req.Interpretation);
            page.Append(con.Frame with { Capture = con.Capture with { Sequence = 2,
                Input = con.Capture.Input with { Direction = direction } } }, con.Interpretation);
            Check((page.LinkedConfirmation(page.Visible()[0]) != null) == (direction == Direction.RX));
        }
    });
}
