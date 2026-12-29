using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Application;

public sealed record ConnectionStatus(ConnectionState State, string Detail, Session? Session = null);

public sealed record SessionSummary(Session Session, int Rx, int Tx, long Parsed, long ParseErrors, long Dropped,
    long ProtocolEvents, long ProtocolErrors, string? LastProtocolError, RemoteRelease? Release, string EndReason);

// 一次显式连接对应一个工作区。故障恢复只替换链路与会话，不清空两页的历史。
public sealed partial class OnlineWorkspace(ILinkProvider provider, LinkOptions options, int queueCapacity = 2048,
    TimeSpan? retryDelay = null, int maxRetries = 3) : IMonitorWorkspace, IAsyncDisposable
{
    private readonly Lock _state = new(), _dispatch = new();
    public ProjectSession Projects { get; init; } = new();
    // 分界点为取得队列计数的时刻。已入队记录先按旧工程分发，协议接收仍可入队。
    internal void ChangeIndex(Action publish) => Change(Bus, publish);

    public GroupIndex? Index { get; init; }
    private readonly Dictionary<ushort, string> _overrides = [];

    // M3 一次仅允许一笔发送。适配器在返回前交付 TX，接收响应和协议事件不能领取编码信息。
    private sealed record LocalWrite(GroupCommand Request, ulong After, System.Collections.Immutable.ImmutableArray<byte> Bytes)
    {
        public bool Matches(Frame frame) => frame is { Kind: FrameKind.Request, Service: Service.组写 } &&
            frame.Capture.Input.Direction == Direction.TX && frame.Capture.Sequence > After &&
            ReferenceEquals(frame.Capture.Session, Request.Expected) &&
            frame.Destination.Value == (Bytes[6] << 8 | Bytes[7]) && frame.Apdu.AsSpan().SequenceEqual(Bytes.AsSpan()[9..]);
    }

    private volatile LocalWrite? _outgoing;
    private readonly Queue<SessionSummary> _completed = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private Task? _worker, _cleanup;
    private bool _closing;
    private volatile LinkStream? _stream;
    private ILinkAdapter? _adapter;
    private volatile ConnectionStatus _status = new(ConnectionState.未连接, "");
    private volatile ProtocolLog _protocol = new();
    public ConnectionStatus Status => _status;
    public Session? Current => Status.Session;
    public Mode? LastMode => _stream?.Session.Mode ?? Mode.Link;
    public MonitorBuffer Group { get; } = new(MonitorKind.Group);
    public MonitorBuffer Bus { get; } = new(MonitorKind.Bus);
    public ProtocolLog Protocol => _protocol;
    public int Rx => _stream?.Rx ?? 0;
    public int Tx => _stream?.Tx ?? 0;
    public int Received => Rx;
    public long Dropped => _stream?.Dropped ?? 0;
    public CaptureLoss[] Loss => _stream?.Loss ?? [];
    public long Parsed => Interlocked.Read(ref _parsed);
    public long ParseErrors => Interlocked.Read(ref _parseErrors);
    private long _parsed, _parseErrors;
    public bool ReleaseFailed { get; private set; }
    public int Recoveries { get; private set; }
    public SessionSummary[] CompletedSessions { get { lock (_state) return _completed.ToArray(); } }

    // 先排空消费者、处理断开响应，再归档。仅保留摘要，不跨会话持有报文字节或协议日志。
    private void Archive(LinkStream stream, string reason)
    {
        Bus.FinishInput();
        var log = stream.Protocol;
        var lastError = log.Snapshot().LastOrDefault(e => e.Error)?.Description;
        lock (_state)
        {
            if (_completed.Count == 8) _completed.Dequeue();
            _completed.Enqueue(new(stream.Session, stream.Rx, stream.Tx, Parsed, ParseErrors, stream.Dropped,
                log.Count, log.Errors, lastError, log.Release, reason));
        }
    }

    public void Connect()
    {
        lock (_state)
        {
            if (_worker != null || _closing) throw new InvalidOperationException("请为新连接建立工作区。");
            _status = new(ConnectionState.连接中, options.Kind.ToString());
            Projects.Attach(this);
            _worker = Task.Run(MaintainAsync);
        }
    }

    public bool CanRecord(MonitorKind monitor) => Current switch
    {
        { Mode: Mode.BusMonitor, Capabilities.RawBusFrames: Support.Yes } => monitor == MonitorKind.Bus,
        { Mode: Mode.Link, Capabilities.LinkFrames: Support.Yes } link => monitor == MonitorKind.Bus ||
            link.Capabilities is { GroupReceive: Support.Yes, ParallelViews: Support.Yes },
        _ => false
    };

    // 两页各自的最后一次有效操作由 _dispatch 串行化。独占只是暂停群组分发。
    private bool _groupRequested, _busRequested;

    public void Record(MonitorKind monitor, bool enabled)
    {
        var page = monitor == MonitorKind.Group ? Group : Bus;
        Change(page, () =>
        {
            if (enabled && !CanRecord(monitor)) return;
            if (monitor == MonitorKind.Group) _groupRequested = enabled;
            else _busRequested = enabled;
            page.SetRecording(enabled);
        });
    }

    // 记录开关、清除和分发共用顺序边界。按操作时队长排空，避免补录已停止期间的报文。
    public void Change(MonitorBuffer page, Action change)
    {
        lock (_dispatch)
        {
            if (_stream is { } stream) Drain(stream);
            change();
        }
    }

    // 手选只作用于本会话本目标。恢复时旧行保留其当时解释，旧选择不可操作新会话。
    public bool SetSampleDpt(MonitorRecord row, string? manual)
    {
        lock (_dispatch)
        {
            if (Current is not { } session || !ReferenceEquals(session, row.Capture.Session) ||
                row.Monitor != MonitorKind.Group || !row.Frame.IsGroup || Group.Paused ||
                !Group.Contains(row.Capture.Key) || row.Frame.Destination.Value is not ushort target ||
                (manual != null && GroupDpt.Bits(manual) == null)) return false;
            if (manual == null) _overrides.Remove(target);
            else _overrides[target] = manual;
            Group.Reinterpret(session, target, manual);
            return true;
        }
    }

    private void Drain(LinkStream stream)
    {
        var reader = stream.Reader;
        for (int i = reader.Count; i > 0 && reader.TryRead(out var input); i--)
        {
            if (input.Capture is not {} capture)
            {
                _managementReplies?.Accept(stream,input);
                continue;
            }
            var frame = FrameDecoder.Decode(capture);
            _readWindow?.Observe(stream,frame);
            Interlocked.Increment(ref _parsed);
            if (frame.Status != ParseStatus.完整) Interlocked.Increment(ref _parseErrors);
            var original = SampleInterpretation.FromIndex(frame, Projects.Current.Index ?? Index);
            if (capture.Session.Mode == Mode.BusMonitor
                ? capture.Session.Capabilities.RawBusFrames == Support.Yes
                : capture.Session.Capabilities.LinkFrames == Support.Yes) Bus.Append(frame, original);
            if (capture.Session.Mode == Mode.Link && frame.IsGroup && capture.Session.Capabilities.ParallelViews == Support.Yes)
            {
                var manual = frame.Destination.Value is ushort target ? _overrides.GetValueOrDefault(target) : null;
                string sent = "";
                if (_outgoing is { } pending && pending.Matches(frame))
                {
                    sent = pending.Request.Dpt;
                    _outgoing = null;
                }
                Group.Append(frame, original.ForGroup(frame, manual, sent));
            }
        }
    }

    private async Task ConsumeAsync(LinkStream stream)
    {
        while (await stream.Reader.WaitToReadAsync().ConfigureAwait(false))
            lock (_dispatch) Drain(stream);
    }

    public async Task<SendResult> SendAsync(GroupCommand command)
    {
        if (!_send.Wait(0)) return new(false, "已有请求正在发送，未排队。");
        try
        {
            Task<SendResult> pending;
            lock (_state)
            {
                string issue = SendPolicy.Validate(Current, command, out var bytes);
                if (issue != "") return new(false, issue);
                if (_closing || _adapter == null || _stream == null) return new(false, "会话已关闭。");
                if (command.Service == Service.组写)
                    _outgoing = new(command, (ulong)_stream.Rx + (ulong)_stream.Tx, bytes);
                pending = _adapter.SendAsync(new(_stream, bytes), _stream.Lifetime);
            }
            return await pending.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return new(false, "会话中断，交付状态未知，不重发。"); }
        catch (Exception error) { return new(false, $"发送异常，不重发。{error.Message}"); }
        finally
        {
            try
            {
                // 同步返回可能早于消费者。按既有分发顺序处理已入队的 TX 后撤销提示，不跨下一笔请求。
                if (_outgoing != null)
                    lock (_dispatch)
                    {
                        if (_stream is { } stream && _outgoing != null) Drain(stream);
                    }
            }
            finally { _outgoing = null; _send.Release(); }
        }
    }

    private void Show(ConnectionState state, string reason)
    {
        lock (_state)
            if (!_closing) _status = new(state, reason);
    }

    private async Task MaintainAsync()
    {
        int failures = 0;
        bool connected = false;
        Mode mode = Mode.Link;
        bool entering = false;
        string fallback = "";
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                ILinkAdapter? adapter = null;
                LinkStream? stream = null;
                Task? consumer = null, receiver = null;
                string reason = "接口停止接收。";
                var change = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    if (failures > 0)
                    {
                        Show(ConnectionState.恢复中, $"第 {failures} 次重连。{_lastFault}");
                        await Task.Delay(retryDelay ?? TimeSpan.FromSeconds(failures), attempt.Token);
                    }
                    attempt.Token.ThrowIfCancellationRequested();
                    var log = _protocol = new ProtocolLog();
                    adapter = mode == Mode.BusMonitor
                        ? ((IExclusiveProvider)provider).CreateMonitor(options, _returnLink!)
                        : provider.Create(options);
                    Show(ConnectionState.识别能力, $"{options.Kind} · {options.Remote}");
                    var profile = await adapter.OpenAsync(log, attempt.Token);
                    attempt.Token.ThrowIfCancellationRequested();
                    if (_returnLink is { } original) CheckMode(profile, original, mode);
                    stream = new(profile, log, Guid.NewGuid(), attempt.Token, queueCapacity, mode);
                    lock (_dispatch)
                    {
                        _overrides.Clear();
                        Bus.WatchInput(stream.Session, () => stream.Dropped);
                        _stream = stream;
                        _parsed = _parseErrors = 0;
                        if (mode == Mode.Link)
                        {
                            if (profile.Capabilities.LinkFrames != Support.Yes) _busRequested = false;
                            if (profile.Capabilities is not { LinkFrames: Support.Yes, ParallelViews: Support.Yes,
                                GroupReceive: Support.Yes }) _groupRequested = false;
                        }
                        Group.SetRecording(mode == Mode.Link && _groupRequested);
                        Bus.SetRecording(_busRequested);
                    }
                    consumer = ConsumeAsync(stream);
                    receiver = adapter.RunAsync(stream, attempt.Token);
                    if (receiver.IsCompleted) { await receiver; throw new IOException("接收器启动即停止。"); }
                    lock (_state)
                    {
                        attempt.Token.ThrowIfCancellationRequested();
                        if (_closing) return;
                        _adapter = adapter;
                        _switch = change;
                        if (connected && failures > 0) Recoveries++;
                        if (mode == Mode.Link && _returnLink != null)
                        {
                            ModeNotice = fallback + "已重新核实并恢复链路。";
                            _returnLink = null;
                            fallback = "";
                        }
                        if (mode == Mode.BusMonitor) ModeNotice = "原始总线独占，只听，群组已暂停。";
                        entering = false;
                        _status = new(ConnectionState.在线就绪, profile.Evidence, stream.Session);
                    }
                    connected = true;
                    failures = 0;
                    await await Task.WhenAny(receiver, consumer, change.Task);
                    if (change.Task.IsCompleted) reason = "用户切换模式。";
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    reason = "用户结束连接。";
                    return;
                }
                catch (Exception error) { reason = error.Message; }
                finally
                {
                    lock (_state)
                    {
                        _adapter = null;
                        _switch = null;
                        if (!_closing) _status = new(ConnectionState.连接中断, reason);
                    }
                    attempt.Cancel();
                    await _send.WaitAsync();
                    _send.Release();
                    if (receiver != null)
                    {
                        try { await receiver; }
                        catch (Exception) when (receiver.IsCompleted) { /* 故障已由主循环记录。 */ }
                    }
                    stream?.Complete();
                    if (adapter != null)
                    {
                        try { await adapter.DisposeAsync(); }
                        catch (Exception error)
                        {
                            ReleaseFailed = true;
                            _status = new(ConnectionState.故障, $"接口清理失败。{error.Message}");
                        }
                    }
                    try { if (consumer != null) await consumer; }
                    finally { if (stream != null) Archive(stream, ReleaseFailed ? Status.Detail : reason); }
                }
                if (ReleaseFailed || _stop.IsCancellationRequested) return;
                if (change.Task.IsCompleted)
                {
                    entering = mode == Mode.Link;
                    mode = entering ? Mode.BusMonitor : Mode.Link;
                    if (entering) lock (_dispatch) Group.SetRecording(false);
                    continue;
                }
                if (entering)
                {
                    fallback = $"独占失败，{reason} ";
                    ModeNotice = fallback + "正在回退。";
                    mode = Mode.Link;
                    entering = false;
                    continue;
                }
                if (mode == Mode.Link && _returnLink != null)
                {
                    Show(ConnectionState.故障, $"{fallback}恢复失败，禁止发送。{reason}");
                    return;
                }
                _lastFault = reason;
                if (!connected || ++failures > maxRetries)
                {
                    Show(ConnectionState.故障, reason);
                    return;
                }
            }
        }
        catch (Exception error) { Show(ConnectionState.故障, error.Message); }
        finally
        {
            Group.SetRecording(false);
            Bus.SetRecording(false);
        }
    }

    private string _lastFault = "";
    public string LastFault => _lastFault;

    public ValueTask DisposeAsync()
    {
        lock (_state)
        {
            if (_cleanup != null) return new(_cleanup);
            _closing = true;
            if (!ReleaseFailed) _status = new(ConnectionState.断开中, "正在释放接口。");
            _stop.Cancel();
            return new(_cleanup = FinishAsync());
        }
    }

    private async Task FinishAsync()
    {
        if (_worker != null) await _worker.ConfigureAwait(false);
        Projects.Detach(this);
        _stop.Dispose();
        if (!ReleaseFailed)
            _status = new(ConnectionState.未连接, $"本地资源已释放，保留记录与计数。{Protocol.Release?.Detail}");
    }
}
