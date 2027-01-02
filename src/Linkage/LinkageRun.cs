using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Events;
using Knx.Simulation;

namespace Knx.Linkage;

public sealed partial class LinkageRun : IAsyncDisposable
{
    public const int QueueLimit = 256, ValidMs = 30000, ReadMs = 3000;
    private const int TraceLimit = 65536;
    private readonly Boundary _boundary;
    private readonly long _revision;
    private readonly IsolatedLine? _line;
    private readonly Simulator? _sim;
    private readonly EventStream.Reader? _reader;
    private readonly EventPublisher _publisher = new();
    private readonly Dictionary<Endpoint,PointState> _state = [];
    private readonly Dictionary<Guid,Route> _maps = [];
    private sealed record Grant(long Version, InputBoundary Start);
    private readonly Dictionary<Guid,Grant> _grants = [];
    private readonly Dictionary<Guid,InputBoundary> _recovered = [];
    private readonly HashSet<(bool Physical,Guid Id)> _offline = [];
    private readonly List<Subscription> _subscriptions = [];
    private readonly Queue<Entry> _history = [];
    public Entry? Last { get; private set; }
    public Entry[] Recent(int count) { lock (Gate) return [.. _history.TakeLast(count)]; }
    private readonly HashSet<Guid> _messages = [];
    private readonly DateTimeOffset _start;
    private Task _release = Task.CompletedTask;
    private long _version;
    private Lock Gate => _boundary.Transactions.Gate;
    public Guid Run => _publisher.Stream.Run;
    public FleetMode Mode { get; }
    public Catalog Catalog { get; }
    public DateTimeOffset Now => _start.AddMilliseconds(Elapsed);
    public long Elapsed { get; private set; }
    public bool Active { get; private set; } = true;
    public string Reason { get; private set; } = "";
    public int Checks { get; private set; }
    public int Denied { get; private set; }
    public int Cancelled { get; private set; }
    public int Loops { get; private set; }
    public int Calls => _line?.Calls ?? 0;
    public int Claims => _line?.Claims ?? 0;
    public int Tx => _line?.Tx ?? 0;
    public int Rx => _line?.Rx ?? 0;
    public int Scheduled => _sim?.Scheduled ?? 0;
    public int Pending { get { lock (Gate) return _queue.Count; } }
    public Entry[] History { get { lock (Gate) return _history.ToArray(); } }
    public Route[] Routes { get { lock (Gate) return [.. _maps.Values]; } }
    public bool Allowed(Guid map) { lock (Gate) return Active && _grants.ContainsKey(map); }
    public PointState State(Endpoint point) { lock (Gate) return _state.GetValueOrDefault(point) ?? new(); }
    public PointValue Simulated(Guid port)
    {
        lock (Gate) return (_sim ?? throw new InvalidOperationException("未启动模拟")).State(port);
    }

    private LinkageRun(Catalog catalog, FleetMode mode, Boundary boundary, long revision, IsolatedLine? line,
        DateTimeOffset start, Route[] routes)
    {
        (Catalog,Mode,_boundary,_revision,_line,_start) = (catalog,mode,boundary,revision,line,start);
        foreach (var route in routes) Install(route);
        if (mode != FleetMode.实物)
        {
            _sim = new(catalog.Virtual,catalog.View,start);
            foreach (var d in catalog.Virtual.Devices.Where(x => x.Enabled && x.Fault == Failure.离线))
            {
                _offline.Add((false,d.Id));
                foreach (var p in d.Ports) _state[catalog.Ports[p.Id].Key] = new(Health:Health.离线);
            }
            _reader = _sim.EventStream.Attach(catalog.Virtual.Project);
        }
        if (boundary.Passive != null && mode != FleetMode.纯模拟)
        {
            var snap = boundary.Passive.Snapshot();
            _seenRows = snap.Appended;
            _lastCapture = snap.Retained.Where(x => ReferenceEquals(x.Capture.Session,boundary.Passive.Session))
                .Select(x => x.Capture.Sequence).DefaultIfEmpty().Max();
        }
    }

    public static async Task<LinkageRun> StartAsync(Catalog catalog, FleetMode mode, Boundary boundary,
        IEnumerable<Route>? routes = null, DateTimeOffset? start = null, CancellationToken token = default)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var saved = routes?.Take(513).ToArray() ?? [];
        long revision;
        lock (boundary.Transactions.Gate)
        {
            if (boundary.Transactions.Busy) throw new InvalidOperationException("诊断、管理或编程事务隔离");
            revision = boundary.Transactions.Revision;
        }
        // 纯模拟也装配有写能力的替身作为禁发探针。真实观察模式根本没有写端。
        var line = boundary.Passive == null ? await IsolatedLine.OpenAsync(token) : null;
        try
        {
            token.ThrowIfCancellationRequested();
            lock (boundary.Transactions.Gate)
            {
                if (boundary.Check(revision,mode != FleetMode.纯模拟) is { Length: > 0 } error)
                    throw new InvalidOperationException(error);
                return new(catalog,mode,boundary,revision,line,start ?? DateTimeOffset.UtcNow,saved);
            }
        }
        catch { if (line != null) await line.DisposeAsync(); throw; }
    }

    public Subscription Subscribe(int capacity = 512)
    {
        lock (Gate)
        {
            _subscriptions.RemoveAll(x => x.Closed);
            if (!Active || _subscriptions.Count >= 16 || capacity is < 1 or > 10000)
                throw new InvalidOperationException("运行已停止或订阅超限");
            var sub = new Subscription(capacity);
            _subscriptions.Add(sub);
            return sub;
        }
    }

    private Entry Log(Source source, Stage stage, Endpoint? point, PointValue? value, string result,
        Entry? parent = null, Quality quality = Quality.正常, string raw = "", Guid? id = null,
        Guid? map = null, DateTimeOffset? occurred = null, CaptureReference? capture = null, BusinessEvent? sim = null)
    {
        var correlation = parent?.Correlation ?? id ?? Guid.NewGuid();
        var item = new Entry(_publisher.Next(correlation,parent?.Id),correlation,parent?.Id,Catalog.View?.Version,
            source,stage,point,value,occurred ?? Now,Now,quality,raw,result,map ?? parent?.Mapping,capture,sim);
        if (_history.Count == 10000) _history.Dequeue();
        _history.Enqueue(item);
        Last = item;
        foreach (var sub in _subscriptions) sub.Post(item);
        return item;
    }

    private bool Reject(string issue, Entry? parent = null, Endpoint? point = null, Guid? map = null)
    {
        Denied++;
        Reason = issue;
        if (Active) Log(Source.系统,Stage.拦截,point ?? parent?.Point,parent?.Value,issue,parent,Quality.已拦截,map:map);
        return false;
    }

    private bool Check()
    {
        if (!Active) return false;
        var issue = _boundary.Check(_revision,Mode != FleetMode.纯模拟);
        if (!Active) return false;
        if (issue == "" && _line?.Current != false) return true;
        Reject(issue == "" ? "接口已断开" : issue);
        Stop(Reason);
        return false;
    }

    private void Install(Route route)
    {
        if (_maps.Count >= 512 || Catalog.Problem(route) != "" ||
            _maps.Values.Any(x => x.From == route.From && x.To == route.To && x.Flow == route.Flow) ||
            !_maps.TryAdd(route.Id,route)) throw new InvalidDataException("映射重复、失效或超限");
    }

    public bool Authorize(Guid map, bool confirmed)
    {
        lock (Gate)
        {
            Checks++;
            if (!Check() || !_maps.TryGetValue(map,out var route) || !route.Enabled || !confirmed ||
                Mode != FleetMode.混合 || route.Flow == Flow.虚拟至实物 && _line == null ||
                Offline(route.From) || Offline(route.To)) return Reject("方向未获许可或对象不可用",map:map);
            if (!TryBoundary(out var start)) return false;
            _grants[map] = new(++_version,start);
            Log(Source.用户操作,Stage.处理结果,route.To,null,"本次运行已授权该方向",map:map);
            return true;
        }
    }

    private bool Offline(Endpoint point) => _offline.Contains((point.Physical,point.Device));

    public void Revoke(Guid map, bool disable = false, bool remove = false)
    {
        lock (Gate)
        {
            if (!Active || !_maps.TryGetValue(map,out var route)) return;
            _grants.Remove(map);
            if (remove) _maps.Remove(map);
            else if (disable) _maps[map] = route with { Enabled = false };
            CancelWhere(x => x.Map == map,"方向授权已撤销");
            Log(Source.用户操作,Stage.取消,route.To,null,remove ? "解除引用" : disable ? "停用" : "撤权",map:map);
        }
    }

    public void SetOnline(Unit unit,bool online)
    {
        lock (Gate)
        {
            if (!Check() || !Catalog.Units.Contains(unit) || !unit.Enabled) return;
            var key = (unit.Physical,unit.Id);
            if (online && unit.Physical && _offline.Contains(key))
            {
                if (!TryBoundary(out var start)) return;
                _recovered[unit.Id] = start;
            }
            if (online ? !_offline.Remove(key) : !_offline.Add(key)) return;
            bool Match(Endpoint p) => (p.Physical,p.Device) == key;
            foreach (var map in Routes.Where(r => Match(r.From) || Match(r.To))) Revoke(map.Id);
            CancelWhere(x => Match(x.Point),"设备上下线");
            foreach (var p in Catalog.Points.Keys.Where(Match))
            {
                var state = State(p);
                _state[p] = state with { Health = online ? Health.未知 : Health.离线, ValidUntil = null,
                    Read = ReadStatus.已取消, Pending = null };
                _reads.Remove(p);
                Log(Source.系统,online ? Stage.恢复 : Stage.离线,p,null,"旧许可不恢复",quality:online ? Quality.正常 : Quality.离线);
            }
            if (!unit.Physical && _sim != null)
            {
                _sim.SetFault(unit.Id,online ? Failure.正常 : Failure.离线);
                DrainSimulation();
            }
        }
    }

    public void Stop(string reason = "用户停止")
    {
        lock (Gate)
        {
            if (!Active) return;
            Reason = reason;
            CancelWhere(_ => true,reason);
            Log(Source.系统,Stage.停止,null,null,reason,quality:Quality.已取消);
            Active = false;
            _grants.Clear();
            _recovered.Clear();
            _reads.Clear();
            _roots.Clear();
            _messages.Clear();
            _reader?.Dispose();
            _sim?.Dispose();
            foreach (var sub in _subscriptions) sub.Dispose();
            _subscriptions.Clear();
            foreach (var pair in _state.ToArray())
                _state[pair.Key] = pair.Value with { Health = Health.离线, ValidUntil = null,
                    Read = pair.Value.Read == ReadStatus.等待 ? ReadStatus.已取消 : pair.Value.Read };
            _publisher.Close();
            _release = _line?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        }
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        return new(_release);
    }
}
