using System.Buffers;
using Knx.Core.Contracts;

namespace Knx.Diagnostics;

public enum ConfirmationStatus
{
    唯一关联, 未确认, 多个请求, 多个确认, 请求方向异常, 确认方向异常, 缺少关联号, 请求未留存, 证据不足
}

// 每页独立。按交付顺序追加，暂停只持有上次可见的有界快照。
public sealed class MonitorBuffer(MonitorKind kind, int capacity = 10_000, int? replayLength = null)
{
    private readonly Lock _sync = new();
    private readonly Queue<MonitorRecord> _history = new(capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity)));
    private IReadOnlyList<MonitorRecord>? _frozen;
    private IReadOnlyList<MonitorRecord>? _visible;
    private Capture? _previous;
    private (Frame Request, MonitorRecord? Match, ConfirmationStatus Status)? _lastCheck;
    // 同一工作区按会话顺序入队。仅保留队首被覆盖的关联号和连续性，不保留帧或建立活动请求索引。
    private CaptureKey? _covered;
    private readonly HashSet<string> _coveredIds = new(StringComparer.Ordinal);
    private bool _incompletePrefix;
    // 各会话依次分发。只记仍有留存的会话，不能用整页的缺口否定另一会话。
    private readonly HashSet<Session> _gaps = [];
    private Session? _input;
    private Func<long>? _dropped;
    private long _dropBaseline;

    // 只读取当前输入的计数。生产者无需取得分发锁或缓存锁，也不用等待下一帧出队。
    public void WatchInput(Session session, Func<long> dropped)
    {
        lock (_sync)
        {
            RefreshLoss();
            _input = session;
            _dropped = dropped;
            _dropBaseline = 0;
        }
    }

    public void FinishInput()
    {
        lock (_sync)
        {
            RefreshLoss();
            _input = null;
            _dropped = null;
        }
    }

    private void RefreshLoss()
    {
        if (_input != null && _previous?.Session == _input && _dropped != null && _dropped() > _dropBaseline)
            MarkGap(_input);
    }

    private void MarkGap(Session session)
    {
        if (_gaps.Add(session)) Invalidate();
    }

    private bool ReplayIncomplete => replayLength is int total && _history.Count != total;

    // 即使最后一条从未进入缓存，也能区分完整文件与连续前缀。暂停显示不改变留存数。
    public bool Incomplete
    {
        get
        {
            lock (_sync)
            {
                RefreshLoss();
                return _gaps.Count > 0 || ReplayIncomplete;
            }
        }
    }
    private long _pauseAppended, _pauseOverwritten, _version;

    public MonitorKind Kind => kind;
    public int Capacity => capacity;
    public int Count { get { lock (_sync) return _history.Count; } }
    public bool Recording { get { lock (_sync) return field; } private set; }
    public bool Paused { get { lock (_sync) return _frozen != null; } }
    public long Appended { get { lock (_sync) return field; } private set; }
    public long ParseFailures { get { lock (_sync) return field; } private set; }
    public long NegativeLinks { get { lock (_sync) return field; } private set; }
    public long NegativeBus { get { lock (_sync) return field; } private set; }
    public long Repeats { get { lock (_sync) return field; } private set; }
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
        _lastCheck = null;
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

    public BusSnapshot BusSnapshot(bool filtered)
    {
        if (Kind != MonitorKind.Bus) throw new InvalidOperationException("只允许截取总线记录。");
        lock (_sync)
        {
            // 只在被覆盖的会话仍占据队首时，才有该会话的残缺前缀需要随文件保留。
            bool covered = Overwritten > 0 && _covered is { } key && _history.TryPeek(out var first)
                && first.Capture.Session.SessionId == key.SessionId && first.Capture.Session.InterfaceId == key.InterfaceId;
            bool incomplete = Incomplete || covered;
            return new(DateTimeOffset.Now, filtered ? Filter : null, Array.AsReadOnly(_history.ToArray()))
                { Incomplete = incomplete };
        }
    }

    public MonitorRecord? Find(CaptureKey key)
    {
        lock (_sync) return _history.FirstOrDefault(row => row.Capture.Key == key);
    }

    public MonitorRecord? LinkedConfirmation(MonitorRecord request) => LinkedConfirmation(request, out _);

    // 只查询总线的当前留存，不使用筛选结果、暂停画面或群组表的记录开关。
    public MonitorRecord? LinkedConfirmation(MonitorRecord request, out ConfirmationStatus status)
    {
        var frame = request.Frame;
        status = ConfirmationStatus.证据不足;
        if (Kind != MonitorKind.Bus || frame.Kind != FrameKind.Request || !frame.IsGroup) return null;
        if (request.Capture.Input.Direction != Direction.TX)
        {
            status = ConfirmationStatus.请求方向异常;
            return null;
        }
        if (string.IsNullOrWhiteSpace(request.Capture.Input.CorrelationId))
        {
            status = ConfirmationStatus.缺少关联号;
            return null;
        }

        MonitorRecord[] snapshot;
        int count;
        long version;
        bool lost;
        ulong previous;
        lock (_sync)
        {
            RefreshLoss();
            if (_lastCheck is { } last && ReferenceEquals(last.Request, frame))
            {
                status = last.Status;
                return last.Match;
            }
            if (_history.Count == 0)
            {
                status = ConfirmationStatus.请求未留存;
                return null;
            }
            version = _version;
            var key = request.Capture.Key;
            previous = 0;
            lost = ReplayIncomplete || _gaps.Contains(request.Capture.Session);
            if (_covered is { } prefix && prefix.SessionId == key.SessionId && prefix.InterfaceId == key.InterfaceId)
            {
                previous = prefix.Sequence;
                lost |= _incompletePrefix || _coveredIds.Contains(request.Capture.Input.CorrelationId);
            }
            count = _history.Count;
            snapshot = ArrayPool<MonitorRecord>.Shared.Rent(count);
            _history.CopyTo(snapshot, 0);
        }

        try
        {
            var match = MatchConfirmation(snapshot.AsSpan(0, count), request, previous, lost, out status);
            lock (_sync)
            {
                // 清除、覆盖或新输入可能发生在锁外核对期间，不把旧结论带到新版本。
                RefreshLoss();
                if (version != _version)
                {
                    status = ConfirmationStatus.证据不足;
                    return null;
                }
                if (status != ConfirmationStatus.请求未留存) _lastCheck = (frame, match, status);
            }
            return match;
        }
        finally { ArrayPool<MonitorRecord>.Shared.Return(snapshot, clearArray: true); }
    }

    // 一次按捕获顺序核对两个方向。正向查所选请求之后的所有确认，反向只计该确认之前的请求。
    private static MonitorRecord? MatchConfirmation(ReadOnlySpan<MonitorRecord> rows, MonitorRecord selectedRow,
        ulong previous, bool lost, out ConfirmationStatus status)
    {
        var request = selectedRow.Frame;
        var selected = request.Capture;
        status = ConfirmationStatus.证据不足;
        if (request.Destination is not { State: Availability.已提供, Value: not null } || request.Apdu.IsDefaultOrEmpty)
            return null;

        int requests = 0;
        bool retained = false;
        MonitorRecord? match = null;
        foreach (var row in rows)
        {
            var frame = row.Frame;
            var capture = frame.Capture;
            if (capture.Session != selected.Session) continue;
            // 首个匹配之后的缺号也可能隐藏竞争确认。回放顺序和原会话身份分别核对。
            if (capture.Sequence != previous + 1) lost = true;
            previous = capture.Sequence;
            if (selected.Session.Origin == Origin.Replay)
            {
                if (row.PartialHistory || row.Historical == null || selectedRow.Historical == null) lost = true;
                if (row.Original.Session != selectedRow.Original.Session) continue;
            }
            if (frame.Kind is not (FrameKind.Request or FrameKind.Confirmation) ||
                capture.Input.CorrelationId != selected.Input.CorrelationId ||
                frame.AddressKind != AddressKind.Group || frame.Destination.Value != request.Destination.Value ||
                !frame.Apdu.AsSpan().SequenceEqual(request.Apdu.AsSpan())) continue;

            if (frame.Kind == FrameKind.Request)
            {
                if (match != null) continue;
                if (capture.Input.Direction != Direction.TX)
                {
                    status = ConfirmationStatus.请求方向异常;
                    return null;
                }
                if (!frame.IsGroup || frame.Destination.State != Availability.已提供) return null;
                if (capture.Sequence == selected.Sequence)
                {
                    if (!capture.Input.Bytes.AsSpan().SequenceEqual(selected.Input.Bytes.AsSpan())) return null;
                    retained = true;
                }
                requests++;
                continue;
            }

            if (capture.Sequence <= selected.Sequence) continue;
            if (capture.Input.Direction != Direction.RX)
            {
                status = ConfirmationStatus.确认方向异常;
                return null;
            }
            if (frame is not { Status: ParseStatus.完整, Service: Service.链路确认, Destination.State: Availability.已提供,
                LinkConfirmation: { State: Availability.已提供, Value: not null } }) return null;
            if (match != null)
            {
                status = ConfirmationStatus.多个确认;
                return null;
            }
            match = row;
        }
        status = !retained ? ConfirmationStatus.请求未留存 :
            match == null ? ConfirmationStatus.未确认 :
            requests > 1 ? ConfirmationStatus.多个请求 :
            lost ? ConfirmationStatus.证据不足 : ConfirmationStatus.唯一关联;
        return status == ConfirmationStatus.唯一关联 ? match : null;
    }

    private void TrackCoverage(Frame removed)
    {
        var key = removed.Capture.Key;
        if (_covered?.SessionId != key.SessionId || _covered?.InterfaceId != key.InterfaceId)
        {
            _coveredIds.Clear();
            _incompletePrefix = false;
            _covered = null;
        }
        if (key.Sequence != (_covered?.Sequence ?? 0) + 1) _incompletePrefix = true;
        _covered = key;
        string id = removed.Capture.Input.CorrelationId;
        if (removed.Kind != FrameKind.Request || string.IsNullOrWhiteSpace(id)) return;
        // 超过页容量后只报告证据缺口。即使重复请求被挤出，也不能将歧义变成唯一。
        if (_coveredIds.Count < Capacity) _coveredIds.Add(id);
        else if (!_coveredIds.Contains(id)) _incompletePrefix = true;
    }

    public void SetRecording(bool recording) { lock (_sync) Recording = recording; }

    public void Append(Frame frame, SampleInterpretation interpretation, Capture? historical = null,
        TimeSpan? originalGap = null, bool partialHistory = false)
    {
        lock (_sync)
        {
            if (!Recording)
            {
                if (Kind == MonitorKind.Bus && _previous?.Session == frame.Capture.Session)
                    MarkGap(frame.Capture.Session);
                return;
            }
            if (Kind == MonitorKind.Group && !frame.IsGroup) return;
            if (partialHistory) MarkGap(frame.Capture.Session);
            var next = frame.Capture;
            TimeSpan? delta = _previous != null && _previous.Session.SessionId == next.Session.SessionId
                && _previous.ClockId == next.ClockId && _previous.Frequency == next.Frequency && next.Frequency > 0
                ? next.Session.Origin == Origin.Online
                    ? next.T0 >= _previous.T0 ? TimeSpan.FromSeconds((next.T0 - _previous.T0) / (double)next.Frequency) : null
                    : next.OriginalTime - _previous.OriginalTime
                : null;
            var row = new MonitorRecord(frame, interpretation, Kind, historical == null ? delta : originalGap)
                { Historical = historical, PartialHistory = partialHistory };
            _previous = next;
            if (Count == Capacity)
            {
                var removed = _history.Dequeue();
                if (Kind == MonitorKind.Bus)
                {
                    TrackCoverage(removed.Frame);
                    var old = removed.Capture.Session;
                    if (old != next.Session && (!_history.TryPeek(out var first) || first.Capture.Session != old))
                        _gaps.Remove(old);
                }
            }
            _history.Enqueue(row);
            Invalidate();
            Appended++;
            if (row.Abnormal) Errors++;
            if (frame.Status != ParseStatus.完整) ParseFailures++;
            if (frame.LinkConfirmation.Value == false) NegativeLinks++;
            if (frame.BusAck.Value == false) NegativeBus++;
            if (frame.Repeated.Value == true) Repeats++;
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
            // 清除后重新划定本页的记录范围。仅保留序号边界，旧请求不能用新确认补齐。
            if (Kind == MonitorKind.Bus && _previous != null) _covered = _previous.Key;
            _previous = null;
            _gaps.Clear();
            _dropBaseline = _dropped?.Invoke() ?? 0;
            _coveredIds.Clear();
            _incompletePrefix = false;
            if (Paused) _frozen = Array.Empty<MonitorRecord>();
            ParseFailures = NegativeLinks = NegativeBus = Repeats = 0;
            Appended = Errors = _pauseAppended = _pauseOverwritten = 0;
            LastResumeLoss = null;
        }
    }

    public bool Contains(CaptureKey key) => Find(key) != null;

    // 仅刷新显示解释。累计异常反映追加当时的诊断，原始字段与记录顺序不变。
    public void Reinterpret(ushort target, bool withIndex, string? manual) =>
        Replace(target, row => row.Capture.Session.Origin == Origin.Offline
            ? SampleInterpretation.From(row.Frame, withIndex, manual) : row.Interpretation);

    public void Reinterpret(Session session, ushort target, string? manual, Session? original = null) =>
        Replace(target, row => ReferenceEquals(row.Capture.Session, session) &&
            (original == null || row.Original.Session == original)
            ? row.Interpretation.Resolve(row.Frame, manual, row.Original.Session.Origin) : row.Interpretation);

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
