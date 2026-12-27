using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static OfflineWorkspace Samples(Mode mode = Mode.Link)
    {
        var w = new OfflineWorkspace(new SampleSource());
        Check(w.Open(mode, true, true));
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        Check(w.Advance(w.Current!, w.Remaining));
        return w;
    }

    private static Task Evidence()
    {
        var w = Samples();
        var rows = w.Bus.Visible();
        Check(w.Group.Count == 12 && rows.Count == 16 && w.Tx == 1 && w.Rx == 15);
        Check(rows[14].Frame is { Repeated.Limited: true, Source.Limited: true, Error: "长度不足" });
        Check(rows[10].Frame.Kind == FrameKind.Request && rows[11].LinkResult == "链路肯定" &&
            rows[11].PhysicalAck == "接口未提供" && rows[12].Frame.Kind == FrameKind.Indication);
        Check(w.Bus.ParseFailures == 1 && w.Bus.NegativeLinks == 1 && w.Bus.Errors == 2);
        var old = w.Current!;
        Check(!w.Open(Mode.BusMonitor, false, false) && w.Current == old && w.Bus.Count == 16);
        Check(w.Open(Mode.BusMonitor, false, true) && !w.Advance(old, 1) && !w.CanRecord(MonitorKind.Group));
        w.Record(MonitorKind.Bus, true);
        Check(w.Advance(w.Current!, 4));
        rows = w.Bus.Visible();
        Check(rows[1].PhysicalAck == "ACK" && rows[1].Frame.RawHex == "CC" && rows[0].PhysicalAck == "不适用");
        Check(rows[2].Frame is { Repeated.Limited: true, Priority.Limited: true, Error: "校验错误" });
        Check(rows[3].Repeat == "是" && w.Bus.Repeats == 1 && w.Bus.Errors == 1);
        w.ExitExclusive();
        Check(w.Current is { Mode: Mode.Link, Origin: Origin.Offline } && w.Current != old && !w.Bus.Recording);
        return Task.CompletedTask;
    }

    private static Task ShortFrames()
    {
        var c = Samples(Mode.BusMonitor).Bus.Visible()[1].Capture;
        var page = new MonitorBuffer(MonitorKind.Bus);
        page.SetRecording(true);
        foreach (var (code, label) in new (byte, string)[] { (0xCC,"ACK"), (12,"NAK"), (192,"BUSY"), (0,"NAK + BUSY"), (255,"解析失败") })
        {
            var f = FrameDecoder.Decode(c with { Input = c.Input with { Bytes = [code] } });
            page.Append(f, SampleInterpretation.From(f, false));
            Check(page.Visible()[^1].PhysicalAck == label && !f.IsGroup && f.LinkConfirmation.State == Availability.不适用);
        }
        Check(page.NegativeBus == 3 && page.Errors == 4 && page.ParseFailures == 1);
        page.Clear();
        Check(page.Errors + page.ParseFailures + page.NegativeBus == 0 && page.Recording);
        return Task.CompletedTask;
    }

    private static async Task CapabilitiesCheck()
    {
        foreach (var support in new[] { Support.Unknown, Support.No })
        {
            var p = new Port();
            p.Link = p.Link with { RawBusFrames = support, GroupRead = support, GroupWrite = support, ParallelViews = support };
            await using var w = p.Connect();
            await Until(() => w.Current != null);
            Check(!w.CanEnterExclusive && !w.RequestMode(w.Current!, Mode.BusMonitor, true) && !w.CanRecord(MonitorKind.Group));
            Check(!(await w.SendAsync(new(w.Current!, Service.组读, "1/2/3"))).Submitted && p.Sends == 0);
        }
        var changed = new Port();
        changed.Raw = changed.Raw with { CanRestoreMode = Support.Unknown };
        await using var next = changed.Connect();
        await Until(() => next.Current != null);
        Check(next.RequestMode(next.Current!, Mode.BusMonitor, true));
        await Until(() => next.Current?.Mode == Mode.Link);
        Check(changed.Opens == 3 && next.ModeNotice.Contains("失败"));
    }

    private static async Task Exclusive()
    {
        var p = new Port();
        await using (var w = p.Connect())
        {
            await Until(() => w.Current != null);
            w.Record(MonitorKind.Group, true);
            w.Record(MonitorKind.Bus, true);
            var original = w.Current!;
            var old = p.Stream;
            Check(!w.RequestMode(original, Mode.BusMonitor, false) && w.Current == original && p.Opens == 1);
            Check(w.RequestMode(original, Mode.BusMonitor, true));
            Check(!(await w.SendAsync(new(original, Service.组读, "1/2/3"))).Submitted);
            await Until(() => w.Current?.Mode == Mode.BusMonitor);
            var raw = w.Current!;
            Check(!w.Group.Recording && w.Bus.Recording && !w.CanRecord(MonitorKind.Group));
            Check(!(await w.SendAsync(new(raw, Service.组写, "1/2/3", "1.001", 1, 1))).Submitted);
            old.Deliver(Direction.RX, RawFormat.TP1, [0xCC], 0, 1);
            p.Stream.Deliver(Direction.RX, RawFormat.TP1, [0xCC], 0, 1);
            await Until(() => w.Bus.Count == 1);
            var previous = p.Stream;
            p.Removed.SetException(new IOException("模拟拔出"));
            await Until(() => w.Current?.Mode == Mode.BusMonitor && w.Current != raw);
            previous.Deliver(Direction.RX, RawFormat.TP1, [0xCC], 0, 1);
            Check(!w.RequestMode(raw, Mode.Link, true) && w.RequestMode(w.Current!, Mode.Link, true));
            await Until(() => w.Current?.Mode == Mode.Link);
            Check(w.Current != original && w.Group.Recording && w.Bus.Recording && w.Bus.Count == 1 &&
                w.Bus.Visible()[0].Confirmation == "ACK" && w.Group.Count == 0 && p.Sends == 0 && w.Recoveries == 1);
        }
        Check(p.Releases == p.Opens);
    }

    private static async Task Fallback()
    {
        foreach (bool fail in new[] { false, true })
        {
            var port = new Port { FailEnter = true };
            await using var w = port.Connect();
            await Until(() => w.Current != null);
            var first = w.Current!;
            w.Record(MonitorKind.Bus, true);
            w.Record(MonitorKind.Group, true);
            port.Stream.Deliver(Direction.RX, RawFormat.cEMI, [0x29], 0, 1);
            await Until(() => w.Bus.Count == 1);
            port.FailRestore = fail;
            Check(w.RequestMode(first, Mode.BusMonitor, true));
            await Until(() => w.Current != null || w.Status.State == ConnectionState.故障);
            Check(w.Bus.Count == 1 && w.Current != first && port.Sends == 0);
            Check(fail ? w.Current == null && w.Status.Detail.Contains("恢复失败") :
                w.Current?.Mode == Mode.Link && w.Group.Recording && w.Bus.Recording && w.ModeNotice.Contains("独占失败"));
        }
    }

    private static Task Filters()
    {
        var w = Samples();
        var page = new MonitorViewModel(w, MonitorKind.Bus);
        page.Update();
        page.Address = "1/2/3";
        page.Repeat = "是";
        page.Type = "L_Data.ind";
        page.Direction = "RX";
        Check(page.Rows.Single().Sequence == 4 && w.Group.Count == 12 && w.Dropped == 0);
        page.Position = "4";
        page.Locate.Execute(null);
        Check(page.Selected?.Sequence == 4);
        page.Reset.Execute(null);
        page.ErrorsOnly = true;
        page.Ack = "链路否定";
        Check(page.Rows.Single().Sequence == 14);
        page.Pause.Execute(null);
        page.Reset.Execute(null);
        Check(page.Rows.Count == 1 && !w.Group.Paused);
        page.Pause.Execute(null);
        Check(w.SetSampleDpt(w.Group.Visible()[0], "5.001"));
        page.Keyword = "5.001";
        Check(page.Rows.Select(x => x.Sequence).SequenceEqual<ulong>([5,8,9]));
        page.Expanded = true;
        Check(page.Columns.Length == 20 && page.Columns.All(c => typeof(RowViewModel).GetProperty(c.Path) != null));
        return Task.CompletedTask;
    }
}
