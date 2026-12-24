using Knx.Core.Contracts;

namespace Knx.Diagnostics;

// 每页独立。按交付顺序追加，暂停只持有上次可见的有界快照。
public sealed class MonitorBuffer(MonitorKind kind, int capacity = 10_000)
{
    private readonly Lock _sync = new();
    private readonly Queue<MonitorRecord> _history = new(capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity)));
    private IReadOnlyList<MonitorRecord>? _frozen;
    private IReadOnlyList<MonitorRecord>? _visible;
    private Capture? _previous;
    private long _pauseAppended, _pauseOverwritten;

    public MonitorKind Kind => kind;
    public int Capacity => capacity;
    public int Count { get { lock (_sync) return _history.Count; } }
    public bool Recording { get { lock (_sync) return field; } private set; }
    public bool Paused => _frozen != null;
    public long Appended { get; private set; }
    public long Errors { get; private set; }
    public long Overwritten => Appended - Count;
    public long AddedWhilePaused => Paused ? Appended - _pauseAppended : 0;
    public long CoveredWhilePaused => Paused ? Overwritten - _pauseOverwritten : 0;
    public long? LastResumeLoss { get; private set; }
    public RecordFilter Filter
    {
        get { lock (_sync) return field; }
        set
        {
            lock (_sync)
            {
                if (field == value) return;
                field = value;
                _visible = null;
            }
        }
    } = new();

    // 没有数据或条件变化时复用只读快照。冻结快照与实时缓存分别失效。
    public IReadOnlyList<MonitorRecord> Visible()
    {
        lock (_sync) return _frozen ?? (_visible ??=
        Array.AsReadOnly(Filter is { Address: "", Service: "", Direction: "", Keyword: "" }
            ? _history.ToArray() : _history.Where(Filter.Matches).ToArray()));
    }

    public void SetRecording(bool recording) { lock (_sync) Recording = recording; }

    public void Append(Frame frame, SampleInterpretation interpretation)
    {
        lock (_sync)
        {
            if (!Recording || (Kind == MonitorKind.Group && !frame.IsGroup)) return;
            var next = frame.Capture;
            TimeSpan? delta = _previous != null && _previous.Session.SessionId == next.Session.SessionId
                && _previous.ClockId == next.ClockId && _previous.Frequency == next.Frequency
                ? next.Session.Origin == Origin.Online
                    ? next.T0 >= _previous.T0 ? TimeSpan.FromSeconds((next.T0 - _previous.T0) / (double)next.Frequency) : null
                    : next.OriginalTime - _previous.OriginalTime
                : null;
            var row = new MonitorRecord(frame, interpretation, Kind, delta);
            _previous = next;
            if (Count == Capacity) _history.Dequeue();
            _history.Enqueue(row);
            _visible = null;
            Appended++;
            if (row.Abnormal) Errors++;
        }
    }

    public void Pause()
    {
        lock (_sync)
        {
            if (Paused) return;
            _frozen = Visible();
            _pauseAppended = Appended;
            _pauseOverwritten = Overwritten;
            LastResumeLoss = null;
        }
    }

    public void Resume()
    {
        lock (_sync)
        {
            if (!Paused) return;
            LastResumeLoss = CoveredWhilePaused;
            _frozen = null;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _history.Clear();
            _visible = null;
            _previous = null;
            if (Paused) _frozen = Array.Empty<MonitorRecord>();
            Appended = Errors = _pauseAppended = _pauseOverwritten = 0;
            LastResumeLoss = null;
        }
    }

    public bool Contains(CaptureKey key) { lock (_sync) return _history.Any(row => row.Capture.Key == key); }

    // 仅刷新显示解释。累计异常反映追加当时的诊断，原始字段与记录顺序不变。
    public void Reinterpret(ushort target, bool withIndex, string? manual) =>
        Replace(target, row => row.Capture.Session.Origin == Origin.Offline
            ? SampleInterpretation.From(row.Frame, withIndex, manual) : row.Interpretation);

    public void Reinterpret(Session session, ushort target, string? manual) =>
        Replace(target, row => ReferenceEquals(row.Capture.Session, session)
            ? row.Interpretation.Resolve(row.Frame, manual) : row.Interpretation);

    private void Replace(ushort target, Func<MonitorRecord, SampleInterpretation> interpret)
    {
        lock (_sync)
        {
            if (Kind != MonitorKind.Group) return;
            int count = Count;
            for (int i = 0; i < count; i++)
            {
                var row = _history.Dequeue();
                if (row.Frame.Destination.Value == target)
                {
                    var next = interpret(row);
                    if (next != row.Interpretation)
                    {
                        row = row with { Interpretation = next };
                        _visible = null;
                    }
                }
                _history.Enqueue(row);
            }
        }
    }
}
