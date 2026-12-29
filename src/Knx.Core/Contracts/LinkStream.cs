using System.Diagnostics;
using System.Threading.Channels;

namespace Knx.Core.Contracts;

public sealed record CaptureLoss(string Stage, ulong First, ulong Last, DateTimeOffset At);

// 序号分配、计数与非阻塞入队在同一临界区。解析、记录、UI 均不进入此处。
public sealed class LinkStream
{
    private readonly Lock _sync = new();
    private readonly Channel<LinkInput> _queue;
    private readonly List<CaptureLoss> _loss = [];
    private static readonly string Clock = $"本机/{Environment.ProcessId}";
    private ulong _sequence;
    private int _rx, _tx;
    private long _dropped;
    private bool _closed;
    public Session Session { get; }
    public ProtocolLog Protocol { get; }
    public CancellationToken Lifetime { get; }
    internal ulong LastSequence { get { lock (_sync) return _sequence; } }
    public int Rx => Volatile.Read(ref _rx);
    public int Tx => Volatile.Read(ref _tx);
    public long Dropped => Interlocked.Read(ref _dropped);
    public CaptureLoss[] Loss { get { lock (_sync) return _loss.ToArray(); } }
    internal ChannelReader<LinkInput> Reader => _queue.Reader;

    internal LinkStream(LinkProfile profile, ProtocolLog log, Guid id, CancellationToken token, int capacity, Mode mode = Mode.Link)
    {
        Session = new(profile.Id, id, Origin.Online, mode, 1, profile.Capabilities) { Evidence = profile.Evidence };
        Lifetime = token;
        Protocol = log;
        _queue = Channel.CreateBounded<LinkInput>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = false
        });
    }

    // 在线适配器收齐业务输入时同步调用。RX 与 TX 在同一处取得 T0 和序号，避免跨线程先取时后争锁。
    public void Deliver(Direction direction, RawFormat format, ReadOnlySpan<byte> raw, int offset, int length)
        => Enqueue(null, direction, format, raw, offset, length);

    // 显式输入的原始时刻照录，不通过调整时间戳消除逆序。
    public void Deliver(Arrival at, Direction direction, RawFormat format, ReadOnlySpan<byte> raw, int offset, int length)
        => Enqueue(at, direction, format, raw, offset, length);

    private void Enqueue(Arrival? observed, Direction direction, RawFormat format, ReadOnlySpan<byte> raw,
        int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > raw.Length - length)
            throw new ArgumentOutOfRangeException(nameof(offset));
        lock (_sync)
        {
            if (_closed || Lifetime.IsCancellationRequested) return;
            var at = observed ?? Arrival.Now();
            ulong number = ++_sequence;
            var input = new Sample($"#{number}", 0, 0, direction, format, [.. raw], "", "", "");
            var capture = new Capture(Session, number, input, at.Time, at.Tick, Clock, Stopwatch.Frequency)
                { LinkOffset = offset, LinkLength = length };
            if (direction == Direction.TX) _tx++;
            else _rx++;
            if (_queue.Writer.TryWrite(new(capture,null))) return;
            _dropped++;
            if (_loss.Count != 0 && _loss[^1].Last + 1 == number)
                _loss[^1] = _loss[^1] with { Last = number };
            else
            {
                if (_loss.Count == 256) _loss.RemoveAt(0);
                _loss.Add(new("在线入队", number, number, at.Time));
            }
        }
    }

    // 与普通输入使用同一个有界队列，独立计损，不计入原始帧序号或收发统计。
    private long _managementLoss;
    private long _fixtureRevision;
    internal long FixtureRevision { get { lock (_sync) return _fixtureRevision; } }
    public long ManagementLoss => Interlocked.Read(ref _managementLoss);
    public void DeliverFixture(ManagementReply reply) => EnqueueFixture(new(null,reply));

    // 必须在该请求最后一条模拟应答之后调用。与应答同序入队、同样计损。
    public void EndFixtureBatch(ManagementRequest request) => EnqueueFixture(new(null,null,request));

    private void EnqueueFixture(LinkInput input)
    {
        lock (_sync)
        {
            if (Session.Capabilities.Management?.Source != ManagementSource.事务模拟 || Session.Mode != Mode.Link)
                throw new InvalidOperationException("此会话不接收模拟管理应答。");
            if (_closed || Lifetime.IsCancellationRequested) return;
            ++_fixtureRevision;
            if (!_queue.Writer.TryWrite(input)) Interlocked.Increment(ref _managementLoss);
        }
    }

    internal void Complete()
    {
        lock (_sync)
        {
            _closed = true;
            _queue.Writer.TryComplete();
        }
    }
}
