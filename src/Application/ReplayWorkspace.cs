using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Application;

public enum Playback { 离线就绪, 回放中, 回放暂停 }

// 只消费经完整校验的内存快照。调用方在同一调度线程推进，无驱动、命令、重连或异步发送引用。
public sealed class ReplayWorkspace : IMonitorWorkspace
{
    private readonly BusHistory _file;
    private readonly Capabilities _caps;
    private readonly Dictionary<(Session Source, ushort Target), string> _manual = [];
    private double _credit;
    private bool _started;
    public ReplayWorkspace(BusHistory file)
    {
        _file = file;
        Bus = NewBus();
        bool raw = file.Rows.Any(r => r.Capture.Session.Mode == Mode.BusMonitor);
        bool parallel = !raw && file.Rows.All(r => r.Capture.Session.Capabilities is
            { ParallelViews: Support.Yes, GroupReceive: Support.Yes, LinkFrames: Support.Yes });
        LastMode = raw ? Mode.BusMonitor : Mode.Link;
        _caps = new(file.Rows.Any(r => r.Capture.Session.Mode == Mode.Link) ? Support.Yes : Support.No,
            raw ? Support.Yes : Support.No, parallel ? Support.Yes : Support.No, parallel ? Support.Yes : Support.No,
            Support.No, Support.Unknown, Support.Unknown, Support.Unknown, Support.Unknown,
            Support.No, Support.No, Support.No);
        Current = NewSession();
    }

    public Session? Current { get; private set; }
    public Mode? LastMode { get; }
    public MonitorBuffer Group { get; private set; } = new(MonitorKind.Group);
    public MonitorBuffer Bus { get; private set; }
    private MonitorBuffer NewBus() => new(MonitorKind.Bus, replayLength: Total);
    public int Rx { get; private set; }
    public int Tx { get; private set; }
    public int Received { get; private set; }
    public long Dropped => 0;
    public int Total => _file.Rows.Count;
    public Playback State { get; private set; }
    public bool CanRecord(MonitorKind monitor) => Current != null &&
        (monitor == MonitorKind.Bus || _caps.ParallelViews == Support.Yes);
    public void Record(MonitorKind monitor, bool enabled)
    {
        if (!enabled || CanRecord(monitor)) (monitor == MonitorKind.Bus ? Bus : Group).SetRecording(enabled);
    }

    private Session NewSession() => new("历史", Guid.NewGuid(), Origin.Replay, LastMode!.Value, 1, _caps)
        { Evidence = $"历史快照 {_file.Taken:O}，只读，原能力无授权作用。" };

    public void Start()
    {
        if (Current == null || State != Playback.离线就绪) return;
        if (_started)
        {
            bool group = Group.Recording, bus = Bus.Recording;
            Current = NewSession();
            Group = new(MonitorKind.Group);
            Bus = NewBus();
            Record(MonitorKind.Group, group);
            Record(MonitorKind.Bus, bus);
            _manual.Clear();
            Rx = Tx = Received = 0;
        }
        _started = true;
        _credit = 0;
        State = Playback.回放中;
    }

    public void Pause() { if (State == Playback.回放中) State = Playback.回放暂停; }
    public void Resume() { if (State == Playback.回放暂停) State = Playback.回放中; }
    public void Stop() => State = Playback.离线就绪;
    public void End()
    {
        Stop();
        Current = null;
        Group.SetRecording(false);
        Bus.SetRecording(false);
        _manual.Clear();
    }

    private double Delay()
    {
        if (Received == 0) return 0;
        var a = _file.Rows[Received - 1].Capture;
        var b = _file.Rows[Received].Capture;
        if (a.Session != b.Session || a.ClockId != b.ClockId || a.Frequency != b.Frequency)
            return Math.Max(0, (b.CapturedAt - a.CapturedAt).TotalMilliseconds);
        return Math.Max(0, a.Session.Origin == Origin.Offline
            ? b.Input.RelativeMs - a.Input.RelativeMs : (b.T0 - (double)a.T0) * 1000 / b.Frequency);
    }

    public bool Advance(Session expected, TimeSpan elapsed, double speed = 1)
    {
        if (State != Playback.回放中 || !ReferenceEquals(Current, expected) ||
            elapsed < TimeSpan.Zero || speed is not (0.25 or 1 or 4 or 16)) return false;
        _credit += elapsed.TotalMilliseconds * speed;
        int before = Received;
        while (Received < Total && Received - before < 256)
        {
            var delay = Delay();
            if (delay > _credit) break;
            _credit -= delay;
            var row = _file.Rows[Received++];
            var original = row.Capture;
            var capture = original with { Session = expected, Sequence = (ulong)Received };
            var frame = row.Frame with { Capture = capture };
            if (capture.Input.Direction == Direction.TX) Tx++;
            if (capture.Input.Direction == Direction.RX) Rx++;
            var info = row.Interpretation;
            if (frame.Kind == FrameKind.Request) info = info with { Note = "历史请求，禁止发送" };
            Bus.Append(frame, info, original, row.PreviousGap, row.PartialHistory);
            if (frame.IsGroup && CanRecord(MonitorKind.Group))
            {
                string? manual = frame.Destination.Value is ushort target ? _manual.GetValueOrDefault((original.Session, target)) : null;
                Group.Append(frame, info.ForGroup(frame, manual, ""), original, row.PreviousGap, row.PartialHistory);
            }
        }
        if (Received == Total) Stop();
        return before != Received;
    }

    public bool SetSampleDpt(MonitorRecord row, string? manual)
    {
        if (Current == null || !ReferenceEquals(Current, row.Capture.Session) || Group.Paused ||
            row.Monitor != MonitorKind.Group || !Group.Contains(row.Capture.Key) ||
            row.Frame.Destination.Value is not ushort target || manual != null && Core.GroupDpt.Bits(manual) == null)
            return false;
        var source = row.Original.Session;
        if (manual == null) _manual.Remove((source, target));
        else _manual[(source, target)] = manual;
        Group.Reinterpret(Current, target, manual, source);
        return true;
    }
}
