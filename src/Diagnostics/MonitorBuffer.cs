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
    private long _pauseAppended, _pauseOverwritten, _version;

    public MonitorKind Kind => kind;
    public int Capacity => capacity;
    public int Count { get { lock (_sync) return _history.Count; } }
    public bool Recording { get { lock (_sync) return field; } private set; }
    public bool Paused { get { lock (_sync) return _frozen != null; } }
    public long Appended { get { lock (_sync) return field; } private set; }
    public long Errors { get { lock (_sync) return field; } private set; }
    public long Overwritten { get { lock (_sync) return Appended - Count; } }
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
                Invalidate();
            }
        }
    } = new();

    private void Invalidate()
    {
        _visible = null;
        _version++;
    }

    // 临界区只复制有界的不可变引用。字符串匹配及 HEX 格式化不占用追加锁。
    public IReadOnlyList<MonitorRecord> Visible()
    {
        MonitorRecord[] rows;
        RecordFilter filter;
        long version;
        lock (_sync)
        {
            if ((_frozen ?? _visible) is { } cached) return cached;
            rows = _history.ToArray();
            filter = Filter;
            version = _version;
        }
        var snapshot = Array.AsReadOnly(filter.IsEmpty ? rows : rows.Where(filter.Matches).ToArray());
        lock (_sync)
        {
            if (_frozen != null) return _frozen;
            // 期间有追加时，下次刷新重新取数，不能把旧快照当成新版本。
            return version == _version ? _visible ??= snapshot : snapshot;
        }
    }

    public GroupSnapshot Snapshot(bool filtered)
    {
        if (Kind != MonitorKind.Group) throw new InvalidOperationException("只允许截取群组记录。");
        lock (_sync)
            return new(DateTimeOffset.Now, filtered ? Filter : null, Paused, Appended, Errors,
                Overwritten, Array.AsReadOnly(_history.ToArray()));
    }

    public MonitorRecord? Find(CaptureKey key)
    {
        lock (_sync) return _history.FirstOrDefault(row => row.Capture.Key == key);
    }

    // 仅使用已经留存、关联号明确、会话和原始业务相同的唯一链路确认。相邻时间不构成关联。
    public MonitorRecord? LinkedConfirmation(MonitorRecord request)
    {
        string id = request.Capture.Input.CorrelationId;
        if (Kind != MonitorKind.Bus || id == "" || request.Frame.Kind != FrameKind.Request || !request.Frame.IsGroup)
            return null;
        MonitorRecord? match = null;
        lock (_sync)
        {
            foreach (var row in _history)
            {
                if (row.Capture.Session.SessionId != request.Capture.Session.SessionId ||
                    row.Capture.Input.CorrelationId != id || row.Capture.Sequence <= request.Capture.Sequence ||
                    row.Frame is not { Kind: FrameKind.Confirmation, Status: ParseStatus.完整,
                        LinkConfirmation.State: Availability.已提供, AddressKind: AddressKind.Group } ||
                    row.Frame.Destination.Value != request.Frame.Destination.Value ||
                    !row.Frame.Apdu.AsSpan().SequenceEqual(request.Frame.Apdu.AsSpan())) continue;
                if (match != null) return null;
                match = row;
            }
        }
        return match;
    }

    public void SetRecording(bool recording) { lock (_sync) Recording = recording; }

    public void Append(Frame frame, SampleInterpretation interpretation)
    {
        lock (_sync)
        {
            if (!Recording || (Kind == MonitorKind.Group && !frame.IsGroup)) return;
            var next = frame.Capture;
            TimeSpan? delta = _previous != null && _previous.Session.SessionId == next.Session.SessionId
                && _previous.ClockId == next.ClockId && _previous.Frequency == next.Frequency && next.Frequency > 0
                ? next.Session.Origin == Origin.Online
                    ? next.T0 >= _previous.T0 ? TimeSpan.FromSeconds((next.T0 - _previous.T0) / (double)next.Frequency) : null
                    : next.OriginalTime - _previous.OriginalTime
                : null;
            var row = new MonitorRecord(frame, interpretation, Kind, delta);
            _previous = next;
            if (Count == Capacity) _history.Dequeue();
            _history.Enqueue(row);
            Invalidate();
            Appended++;
            if (row.Abnormal) Errors++;
        }
    }

    public void Pause()
    {
        var visible = Visible();
        lock (_sync)
        {
            if (Paused) return;
            _frozen = visible;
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
            Invalidate();
            _previous = null;
            if (Paused) _frozen = Array.Empty<MonitorRecord>();
            Appended = Errors = _pauseAppended = _pauseOverwritten = 0;
            LastResumeLoss = null;
        }
    }

    public bool Contains(CaptureKey key) => Find(key) != null;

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
                        Invalidate();
                    }
                }
                _history.Enqueue(row);
            }
        }
    }
}
