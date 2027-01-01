namespace Knx.Events;

// 唯一写端留在生产者。公开的流只允许附加一次，关闭即失效，不维护退役 GUID 集合。
public sealed class EventPublisher
{
    private long _sequence;
    public EventStream Stream { get; } = new();

    public EventId Next(Guid correlation, EventId? cause)
    {
        if (Stream.Closed || correlation == Guid.Empty ||
            cause is { } p && (p.Run != Stream.Run || p.Mark?.Correlation != correlation))
            throw new InvalidOperationException("事件源已关闭或父事件与本次操作不符。");
        return new(Stream.Run, checked(++_sequence), new(correlation, cause?.Sequence));
    }

    public void Close() => Stream.Close();
}

// 标记随编号在父事件、调度任务和直接子事件间共享，不持有父链或历史行。
internal sealed class EventMark(Guid correlation, long? parent)
{
    public Guid Correlation => correlation;
    public long? Parent => parent;
    public bool Accepted { get; set; }
}

public readonly record struct EventId
{
    public Guid Run { get; }
    public long Sequence { get; }
    internal EventMark? Mark { get; }

    // 纯数字引用可用于核对和显示，没有事件投递能力。
    public EventId(Guid run, long sequence) => (Run, Sequence) = (run, sequence);
    internal EventId(Guid run, long sequence, EventMark mark) : this(run, sequence) => Mark = mark;
    public bool Equals(EventId other) => Run == other.Run && Sequence == other.Sequence;
    public override int GetHashCode() => HashCode.Combine(Run, Sequence);
}

public sealed class EventStream
{
    private readonly object _gate = new();
    private bool _attached, _closed;
    public Guid Run { get; } = Guid.NewGuid();
    internal EventStream() { }
    internal bool Closed { get { lock (_gate) return _closed; } }
    internal void Close() { lock (_gate) _closed = true; }

    public Reader Attach(ProjectVersion? project)
    {
        lock (_gate)
        {
            if (_closed || _attached) throw new InvalidOperationException("运行已关闭或已附加。");
            _attached = true;
            return new(this, project);
        }
    }

    public sealed class Reader : IDisposable
    {
        private readonly EventStream _stream;
        private readonly ProjectVersion? _project;
        private long _last;
        internal Reader(EventStream stream, ProjectVersion? project) => (_stream, _project) = (stream, project);
        public Guid Run => _stream.Run;

        public bool Accept(BusinessEvent e)
        {
            lock (_stream._gate)
            {
                if (_stream._closed || e.Id.Run != Run || e.Id.Sequence <= _last || e.Project != _project ||
                    e.Source != EventSource.虚拟设备 || e.Capture != null || e.Id.Mark is not { } mark ||
                    e.Correlation != mark.Correlation || e.Cause?.Sequence != mark.Parent) return false;
                if (e.Cause is { } parent && (parent.Run != Run || parent.Sequence >= e.Id.Sequence ||
                    parent.Mark is not { Accepted: true } receipt || receipt.Correlation != e.Correlation)) return false;
                mark.Accepted = true;
                _last = e.Id.Sequence;
                return true;
            }
        }

        public void Dispose() => _stream.Close();
    }
}
