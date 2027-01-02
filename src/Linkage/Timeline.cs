using Knx.Events;

namespace Knx.Linkage;

public enum Source { 用户操作, 内部联动, 虚拟设备, 隔离替身, KNX接收, 离线回放, 系统 }
public enum Stage { 控制请求, 处理结果, 主动读取, 待发送, 发送结果, 通信确认, 被动反馈, 读取响应, 模拟状态, 反馈对照,
    无响应, 超时, 迟到响应, 重复响应, 异常响应, 乱序, 拦截, 过期, 离线, 恢复, 取消, 停止 }
public enum Health { 未知, 在线, 离线, 异常, 过期 }
public enum ReadStatus { 未读取, 等待, 已响应, 无响应, 超时, 异常, 已取消 }

public sealed record Entry(EventId Id, Guid Correlation, EventId? Parent, ProjectVersion? Project,
    Source Source, Stage Stage, Endpoint? Point, PointValue? Value, DateTimeOffset Occurred,
    DateTimeOffset Received, Quality Quality, string Raw, string Result, Guid? Mapping,
    CaptureReference? Capture, BusinessEvent? Simulation)
{
    public string Summary => $"{Id.Sequence}  {Received:HH:mm:ss.fff}  {Source} · {Stage} · {Quality}  {Point?.Label}  {Value}  {Result}";
    public string Detail => $"{Summary}\n运行 {Id.Run:N}  父 {Parent?.Sequence}  关联 {Correlation:N}  方向 {Mapping:N}\n" +
        $"工程 {Project?.Id:N} r{Project?.Revision}  设备 {Point?.Device:N}  原始输入 {Raw}  来源时间 {Occurred:O}  捕获 {Capture}";
}

public sealed record PointState(Entry? Request = null, Entry? Pending = null, Entry? Sent = null,
    Entry? Confirmation = null, Entry? Actual = null, Entry? Fixture = null, Entry? Simulated = null,
    Entry? Mirror = null, Health Health = Health.未知, ReadStatus Read = ReadStatus.未读取,
    long? ValidUntil = null, Entry? Target = null)
{
    public bool? Different => (Target?.Value, (Actual ?? Fixture)?.Value) is ({ } a, { } b)
        ? a != b : null;
}

// 每个消费者各自拉取。队列满只丢该观察者的旧行。扩展和核心均不在调用栈中执行订阅者代码。
public sealed class Subscription : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Queue<Entry> _queue = [];
    private readonly int _capacity;
    internal Subscription(int capacity) => _capacity = capacity;
    public long Lost { get; private set; }
    public bool Closed { get; private set; }
    internal void Post(Entry item)
    {
        lock (_gate)
        {
            if (Closed) return;
            if (_queue.Count == _capacity) { _queue.Dequeue(); Lost++; }
            _queue.Enqueue(item);
        }
    }
    public bool TryRead(out Entry? item) { lock (_gate) return _queue.TryDequeue(out item); }
    public void Consume(Action<Entry> receive)
    {
        try { while (TryRead(out var item)) receive(item!); }
        catch { Dispose(); throw; }
    }
    public void Dispose()
    {
        lock (_gate) { Closed = true; Lost += _queue.Count; _queue.Clear(); }
    }
}
