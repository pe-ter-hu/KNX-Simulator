using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Knx.Application")]

namespace Knx.Core.Contracts;

public enum Transport { Tunneling, Routing, Usb }
public enum ConnectionState { 未连接, 连接中, 识别能力, 在线就绪, 连接中断, 恢复中, 断开中, 故障 }
public sealed record PortChoice(string Id, string Label);
public sealed record LinkOptions(Transport Kind, string LocalId, string Remote = "", int Port = 3671,
    ushort RoutingSource = 0);
public sealed record LinkProfile(string Id, Capabilities Capabilities, string Evidence);
public sealed record SendResult(bool Submitted, string Message, bool? ProtocolAck = null);
public readonly record struct Arrival(DateTimeOffset Time, long Tick)
{
    public static Arrival Now() => new(DateTimeOffset.Now, Stopwatch.GetTimestamp());
}

public interface ILinkProvider
{
    IReadOnlyList<PortChoice> List(Transport kind);
    ILinkAdapter Create(LinkOptions options);
}

// 每个实例只服务一次连接。协商完成前没有业务发送通道。
public interface ILinkAdapter : IAsyncDisposable
{
    Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token);
    Task RunAsync(LinkStream stream, CancellationToken token);
    Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token);
}

// 只有应用协调层能签发。不能将验证后的命令用于第二次发送或替换其中的字节。
public sealed class AuthorizedFrame
{
    private readonly LinkStream _owner;
    private readonly ImmutableArray<byte> _bytes;
    private int _used;

    internal AuthorizedFrame(LinkStream owner, ImmutableArray<byte> bytes) => (_owner, _bytes) = (owner, bytes);

    public ImmutableArray<byte> Claim(LinkStream stream)
    {
        if (!ReferenceEquals(stream, _owner) || Interlocked.Exchange(ref _used, 1) != 0)
            throw new InvalidOperationException("发送许可已过期或与当前会话不符。");
        _owner.Lifetime.ThrowIfCancellationRequested();
        return _bytes;
    }
}

public sealed record ProtocolEvent(Arrival At, Direction Direction, string Description,
    ImmutableArray<byte> Raw, bool Error, bool? ProtocolAck);

// 传输控制事件与业务输入分别记账，保留最近 128 条供定位。
public sealed class ProtocolLog
{
    private readonly Queue<ProtocolEvent> _events = new();
    private readonly Lock _sync = new();
    private long _count, _errors;
    public long Count => Interlocked.Read(ref _count);
    public long Errors => Interlocked.Read(ref _errors);
    public ProtocolEvent[] Snapshot() { lock (_sync) return _events.ToArray(); }

    public void Note(Arrival at, Direction direction, string description, ReadOnlySpan<byte> raw,
        bool error = false, bool? ack = null)
    {
        lock (_sync)
        {
            if (_events.Count == 128) _events.Dequeue();
            _events.Enqueue(new(at, direction, description, [.. raw], error, ack));
            Interlocked.Increment(ref _count);
            if (error) Interlocked.Increment(ref _errors);
        }
    }
}
