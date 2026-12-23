using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;

internal static partial class Program
{
    private static void Recording()
    {
        var w = new OfflineWorkspace(new SampleSource());
        w.Record(MonitorKind.Group, true);
        Equal(false, w.Group.Recording);
        w.Open(Mode.Link, true, false);
        Equal(false, w.Group.Recording || w.Bus.Recording);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        Feed(w, 3);
        w.Record(MonitorKind.Group, false);
        Feed(w, 5);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Group, true);
        Feed(w);
        Equal("L01 L02 L03 L09 L11 L13 L16", Ids(w.Group));
        Equal(16, w.Bus.Count);
        w.Bus.Clear();
        Equal((7, 0, 16, true), (w.Group.Count, w.Bus.Count, w.Received, w.Bus.Recording));
        var other = Start();
        Feed(other, 9);
        other.Group.Clear();
        Feed(other);
        Equal("L11 L13 L16", Ids(other.Group));
        Equal((16, 16, 0L), (other.Received, other.Bus.Count, other.Group.Errors));
    }

    private static void Freeze()
    {
        var w = Start();
        var g = w.Group;
        Feed(w, 3);
        g.Pause();
        Feed(w, 6);
        Equal((3, 9, 9, 6L), (g.Visible().Count, g.Count, w.Bus.Count, g.AddedWhilePaused));
        g.Resume();
        Equal((9, 0L), (g.Visible().Count, g.LastResumeLoss!.Value));
        g.Pause();
        g.Filter = new("1/2/3", "组写", "RX");
        Equal(9, g.Visible().Count);
        w.Record(MonitorKind.Group, false);
        Feed(w, 2);
        g.Resume();
        Equal("L03 L04", Ids(g));
        w.Bus.Pause();
        w.Bus.Clear();
        Feed(w);
        Equal((true, true, 0, 5), (w.Bus.Paused, w.Bus.Recording, w.Bus.Visible().Count, w.Bus.Count));
        w.Bus.Resume();
        Equal("L12 L13 L14 L15 L16", Ids(w.Bus));
        Equal(9, g.Count);
    }

    private static void Interpretation()
    {
        var w = Start();
        Feed(w);
        w.Group.Filter = new("1/2/3", "组写", "RX");
        Equal("L03 L04 L16", Ids(w.Group));
        w.Group.Filter = w.Group.Filter with { Keyword = "00 81" };
        Equal("L16", Ids(w.Group));
        w.Group.Filter = new();
        Equal(12, w.Group.Visible().Count);
        var row = w.Group.Visible()[6];
        Equal(false, w.SetSampleDpt(w.Bus.Visible()[14], "1.001"));
        Equal(true, w.SetSampleDpt(row, "5.001"));
        Equal("50.2%", w.Group.Visible()[6].Interpretation.Value);
        Equal(true, w.SetSampleDpt(row, null));
        Equal("HEX 80", w.Group.Visible()[6].Interpretation.Value);
        Equal("DPT冲突", w.Group.Visible()[6].Issue);
        var bare = Start(indexed: false);
        Feed(bare);
        Equal(Ids(w.Group), Ids(bare.Group));
        Equal("—", bare.Group.Visible()[0].Interpretation.TargetName);
        Equal("50.2%", bare.Group.Visible()[8].Interpretation.Value);
        Equal(true, w.Bus.Visible().Zip(bare.Bus.Visible()).All(x => x.First.Frame.RawHex == x.Second.Frame.RawHex));
    }

    private sealed class BrokenReturn : ISampleSource
    {
        private int _loads;
        public IReadOnlyList<Sample> Load(Mode mode, bool withIndex) => ++_loads > 2 ?
            throw new InvalidDataException("前序样例失效") : new SampleSource().Load(mode, withIndex);
    }

    private static void Sessions()
    {
        var w = Start();
        Feed(w, 11);
        var l = w.Current!;
        Equal((Support.No, Support.No, Support.No), (l.Capabilities.GroupRead, l.Capabilities.GroupWrite, l.Capabilities.CanRestoreMode));
        Equal("历史请求", w.Group.Visible().Last().Interpretation.Note);
        Equal(false, w.Open(Mode.BusMonitor, true, false));
        Equal((l, 11, 5), (w.Current!, w.Received, w.Remaining));
        Equal(true, w.Open(Mode.BusMonitor, false, true));
        var r = w.Current!;
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        Equal(false, w.Group.Recording);
        Equal(false, w.Advance(l, 1));
        Equal(false, w.Advance(r with { CapabilityRevision = 2 }, 1));
        Equal(false, w.Advance(r with { Origin = Origin.Replay }, 1));
        Equal(0, w.Received);
        Feed(w);
        Equal((0, 4), (w.Group.Count, w.Bus.Count));
        w.ExitExclusive();
        Equal((Mode.Link, true, 0, 16, false), (w.Current!.Mode, w.WithIndex, w.Received, w.Remaining, w.Group.Recording));
        Equal(false, l.SessionId == w.Current.SessionId || w.Advance(l, 1));
        var direct = Start(Mode.BusMonitor);
        Feed(direct);
        direct.ExitExclusive();
        Equal(null, direct.Current);
        Equal(4, direct.Bus.Count);
        var failure = new OfflineWorkspace(new BrokenReturn());
        failure.Open(Mode.Link, true, true);
        failure.Open(Mode.BusMonitor, false, true);
        failure.ExitExclusive();
        Equal(null, failure.Current);
        Equal(true, failure.Message.Contains("失效"));
    }

    private static void Capacity()
    {
        var w = Start();
        Feed(w);
        var valid = w.Group.Visible().Last();
        var page = new MonitorBuffer(MonitorKind.Group);
        page.SetRecording(true);
        void Append(ulong seq) => page.Append(valid.Frame with { Capture = valid.Capture with { Sequence = seq } }, valid.Interpretation);
        for (ulong i = 1; i <= 10_000; i++) Append(i);
        Equal(0L, page.Overwritten);
        page.Pause();
        Append(10_001);
        Equal(1L, page.Overwritten);
        for (ulong i = 10_002; i <= 10_500; i++) Append(i);
        Equal(1UL, page.Visible()[0].Capture.Sequence);
        page.Resume();
        Equal(500L, page.LastResumeLoss);
        for (ulong i = 10_501; i <= 30_000; i++) Append(i);
        Equal((30_000L, 10_000, 20_000L), (page.Appended, page.Count, page.Overwritten));
        Equal(true, page.Visible().Select(r => (int)r.Capture.Sequence).SequenceEqual(Enumerable.Range(20_001, 10_000)));
        var tiny = new OfflineWorkspace(new SampleSource(), inputCapacity: 2);
        tiny.Open(Mode.Link, true, true);
        tiny.Record(MonitorKind.Group, true);
        Feed(tiny, 5);
        Equal((5, 2, 3L, 0L), (tiny.Received, tiny.Group.Count, tiny.Dropped, tiny.Group.Overwritten));
        Equal((3UL, 5UL), (tiny.Loss.Single().First, tiny.Loss.Single().Last));
        tiny.Group.Clear();
        Feed(tiny, 1);
        Equal((3L, "L06"), (tiny.Dropped, Ids(tiny.Group)));
    }
}
