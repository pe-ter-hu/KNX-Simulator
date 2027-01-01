using Knx.Events;

namespace Knx.Simulation;

public enum RunState { 运行, 暂停, 停止, 故障 }

// 每次启动使用新的实例。所有命令串行化，同一时刻按入队顺序处理，无系统计时器和外部回调。
public sealed partial class Simulator : IBusinessEvents, IDisposable
{
    private sealed class Trace(Guid correlation)
    {
        public readonly Guid Correlation = correlation;
        public readonly HashSet<Guid> Visited = [];
    }

    private sealed record Endpoint(Device Device, Port Port);
    private sealed record Work(Guid Device, Action Action);
    private readonly Lock _gate = new();
    private readonly DateTimeOffset _start;
    private readonly Configuration _config;
    private readonly Dictionary<Guid, Endpoint> _endpoints = [];
    private readonly Dictionary<Guid, Failure> _faults = [];
    private readonly Dictionary<Guid, decimal> _state = [];
    private readonly ILookup<string, Endpoint> _inputs;
    private readonly HashSet<Guid> _requests = [];
    private readonly SortedDictionary<(long Due, long Order), Work> _jobs = [];
    private readonly Queue<BusinessEvent> _events = [];
    private readonly int _capacity;
    private long _now, _order, _lost;
    private RunState _mode = RunState.运行;
    private readonly EventPublisher _publisher = new();
    public EventStream EventStream => _publisher.Stream;
    public Guid Run => EventStream.Run;
    public RunState Mode { get { lock (_gate) return _mode; } }
    public long ElapsedMs { get { lock (_gate) return _now; } }
    public int Pending { get { lock (_gate) return _events.Count; } }
    public int Scheduled { get { lock (_gate) return _jobs.Count; } }
    public long Lost { get { lock (_gate) return _lost; } }
    public long Cancelled { get; private set; }
    public long Loops { get; private set; }
    public string Error { get; private set; } = "";

    public Simulator(Configuration config, ProjectView? project = null, DateTimeOffset? start = null, int capacity = 4096)
    {
        config.Validate(project);
        if (capacity is < 1 or > 65536) throw new ArgumentOutOfRangeException(nameof(capacity));
        _config = config;
        _capacity = capacity;
        _start = start ?? DateTimeOffset.UtcNow;
        foreach (var d in config.Devices.Where(d => d.Enabled))
        {
            _faults.Add(d.Id, d.Fault);
            foreach (var p in d.Ports)
            {
                _endpoints.Add(p.Id, new(d, p));
                if (!p.Writable) _state[p.Id] = p.Initial;
            }
            ScheduleSensor(d);
        }
        _inputs = _endpoints.Values.Where(x => x.Port.Writable && x.Port.Group != "").ToLookup(x => x.Port.Group);
    }

    public bool TryRead(out BusinessEvent? item)
    {
        lock (_gate) return _events.TryDequeue(out item);
    }

    private void RequireRunning()
    {
        if (_mode != RunState.运行) throw new InvalidOperationException("模拟未运行。");
    }

    public void Pause() { lock (_gate) { RequireRunning(); _mode = RunState.暂停; } }
    public void Resume()
    {
        lock (_gate)
        {
            if (_mode != RunState.暂停) throw new InvalidOperationException("只有暂停的模拟可以恢复。");
            _mode = RunState.运行;
        }
    }

    private void Halt(RunState mode)
    {
        _mode = mode;
        _publisher.Close();
        Cancelled += _jobs.Count;
        _jobs.Clear();
        // 终止时只固化当前插值，不向已满的队列追加取消事件。
        foreach (var id in _fades.Keys)
        {
            var (device, port) = _endpoints[id];
            _state[id] = Current(port);
            if (port.Channel == Channel.亮度) SyncPower(device);
        }
        _fades.Clear();
        _requests.Clear();
        _lost += _events.Count;
        _events.Clear();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_mode is RunState.运行 or RunState.暂停) Halt(RunState.停止);
        }
    }

    // 非法外部输入在入队前拒绝。运行期异常（包括容量耗尽）只停当前实例，丢弃数可查。
    private void Execute(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Error = ex.Message;
            Halt(RunState.故障);
            throw;
        }
    }

    private void Enqueue(Device d, int delay, Action action)
    {
        if (_jobs.Count >= 2048) throw new InvalidOperationException("模拟调度队列已满。");
        _jobs.Add((checked(_now + delay), ++_order), new(d.Id, action));
    }

    private void Drain(long until)
    {
        int budget = 8192;
        while (_jobs.Count != 0)
        {
            var first = _jobs.First();
            if (first.Key.Due > until) break;
            if (--budget < 0) throw new InvalidOperationException("单步调度超限。");
            _jobs.Remove(first.Key);
            _now = first.Key.Due;
            first.Value.Action();
        }
        _now = until;
    }

    public void Advance(int milliseconds)
    {
        lock (_gate)
        {
            if (milliseconds is < 0 or > 86400000) throw new ArgumentOutOfRangeException(nameof(milliseconds));
            if (_mode == RunState.暂停) return;
            RequireRunning();
            Execute(() => Drain(checked(_now + milliseconds)));
        }
    }

    private EventId Emit(Trace trace, EventId? cause, Device d, Port p, EventKind kind, decimal? value,
        Quality quality = Quality.正常)
    {
        if (_events.Count >= _capacity)
        {
            _lost++;
            throw new InvalidOperationException("事件队列已满，模拟已隔离。请缩小单步或降低上报频率。");
        }
        EventId id = _publisher.Next(trace.Correlation, cause);
        _events.Enqueue(new(id, trace.Correlation, cause, EventSource.虚拟设备,
            _start.AddMilliseconds(_now), _now, _config.Project, d.Id, d.Name, d.Address,
            p.Id, p.Number, p.Name, p.Group, p.Dpt, value == null ? null : Profiles.Spec(p.Channel).Check(value.Value),
            kind, quality));
        return id;
    }

    private Endpoint Get(Guid port) => _endpoints.TryGetValue(port, out var endpoint)
        ? endpoint : throw new InvalidDataException("对象不存在或设备已停用。");

    public PointValue State(Guid port)
    {
        lock (_gate)
        {
            var p = Get(port).Port;
            if (p.Writable) throw new InvalidDataException("输入指令不是设备状态。");
            return Profiles.Spec(p.Channel).Check(Current(p));
        }
    }

    public Failure Fault(Guid device) { lock (_gate) return _faults[device]; }

    public void SetFault(Guid device, Failure failure)
    {
        lock (_gate)
        {
            RequireRunning();
            if (!Enum.IsDefined(failure) || !_faults.TryGetValue(device, out var previous))
                throw new InvalidDataException("故障类型、设备或启用状态无效。");
            if (previous == failure) return;
            var d = _config.Find(device);
            Execute(() =>
            {
                foreach (var p in d.Ports.Where(p => !p.Writable)) Interrupt(d, p);
                foreach (var key in _jobs.Where(x => x.Value.Device == device).Select(x => x.Key).ToArray())
                {
                    _jobs.Remove(key);
                    Cancelled++;
                }
                _faults[device] = failure;
                Emit(new(Guid.NewGuid()), null, d, d.Ports[0], EventKind.故障变化, null, FaultQuality(failure));
                ScheduleSensor(d);
            });
        }
    }

    private static Quality FaultQuality(Failure fault) => fault switch
    {
        Failure.无响应 => Quality.无响应, Failure.超时 => Quality.超时, Failure.离线 => Quality.离线,
        Failure.错误反馈 => Quality.错误反馈, Failure.状态不一致 => Quality.不一致, _ => Quality.正常
    };

    // 指令按本次运行内的消息身份去重。相同值、不同身份仍分别处理。
    private Trace? Begin(Guid? message)
    {
        if (message == Guid.Empty) throw new InvalidDataException("消息标识为空。");
        if (message is not Guid id) return new(Guid.NewGuid());
        if (_requests.Contains(id)) return null;
        if (_requests.Count >= 65536) throw new InvalidOperationException("本次运行的消息标识已满，请停止后重启。");
        _requests.Add(id);
        return new(id);
    }

    public bool Submit(Guid port, string dpt, PointValue? value, Guid? message = null)
    {
        lock (_gate)
        {
            RequireRunning();
            var target = Get(port);
            var p = target.Port;
            if (p.Dpt != dpt || value == null && p.Writable ||
                value is { } v && Profiles.Spec(p.Channel).Check(v.Number) != v)
                throw new InvalidDataException("读写方向、类型或 DPT 不符。");
            var trace = Begin(message);
            if (trace == null) return false;
            Execute(() =>
            {
                Request(target, value?.Number, trace, null);
                Drain(_now);
            });
            return true;
        }
    }

    public bool WriteGroup(string group, string dpt, PointValue value, Guid? message = null)
    {
        lock (_gate)
        {
            RequireRunning();
            var targets = _inputs[group].ToArray();
            if (targets.Length is 0 or > 128 || targets.Any(x => x.Port.Dpt != dpt ||
                Profiles.Spec(x.Port.Channel).Check(value.Number) != value))
                throw new InvalidDataException("组内输入对象须为 1～128 个且类型、值须匹配。");
            var trace = Begin(message);
            if (trace == null) return false;
            Execute(() =>
            {
                foreach (var target in targets) Request(target, value.Number, trace, null);
                Drain(_now);
            });
            return true;
        }
    }

    private void Request(Endpoint target, decimal? value, Trace trace, EventId? cause, bool periodic = false)
    {
        var (d, p) = target;
        if (!trace.Visited.Add(p.Id) || trace.Visited.Count > 128)
        {
            Loops++;
            Emit(trace, cause, d, p, EventKind.回环拦截, null, Quality.已拦截);
            return;
        }
        var kind = periodic ? (d.Step == 0 ? EventKind.周期上报 : EventKind.周期变化) :
            value == null ? EventKind.模拟读取 : p.Writable ? EventKind.控制请求 : EventKind.主动输入;
        var request = Emit(trace, cause, d, p, kind, value);
        var failure = _faults[d.Id];
        if (failure is Failure.离线 or Failure.无响应)
        {
            Emit(trace, request, d, p, EventKind.处理结果, null, FaultQuality(failure));
            return;
        }
        if (failure == Failure.超时 || d.DelayMs >= d.TimeoutMs)
        {
            Enqueue(d, d.TimeoutMs, () => Emit(trace, request, d, p, EventKind.处理结果, null, Quality.超时));
            return;
        }
        Enqueue(d, d.DelayMs, () =>
        {
            // 排队时只有周期意图。到期时再取当前状态，手动输入和周期变化按执行顺序生效。
            if (periodic && d.Step != 0)
            {
                var spec = Profiles.Spec(p.Channel);
                decimal next = Current(p) + d.Step;
                if (next > spec.Max) next = spec.Min;
                else if (next < spec.Min) next = spec.Max;
                Apply(d, p, next, trace, request, true);
            }
            else if (value == null)
            {
                var processed = Emit(trace, request, d, p, EventKind.处理结果, null);
                Report(d, p, trace, processed, !periodic);
            }
            else Apply(d, p, value.Value, trace, request, false);
        });
    }

    private void ScheduleSensor(Device d)
    {
        if (d.PeriodMs == 0 || _faults[d.Id] == Failure.离线) return;
        Enqueue(d, d.PeriodMs, () =>
        {
            Request(Get(d.Ports[0].Id), null, new(Guid.NewGuid()), null, true);
            ScheduleSensor(d);
        });
    }
}
