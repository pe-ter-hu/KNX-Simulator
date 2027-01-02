using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Events;
using Knx.Simulation;

namespace Knx.Linkage;

public sealed partial class LinkageRun
{
    private sealed record ActionItem(Entry Request, Endpoint Point, Guid? Map, long Version, long Due, long Expire);
    private sealed record OriginTrace(Entry? Parent, bool FromBus, long Version);
    private readonly List<ActionItem> _queue = [];
    private readonly Dictionary<Guid,OriginTrace> _roots = [];
    private bool _flushing;
    internal Func<Task>? BeforeDelivery { get; set; }
    internal SendResult Response { set => _line!.Result = value; }

    // 每次人工实物操作必须给出本次确认。自动操作只能来自内部映射，不能把虚拟确认提升为实物许可。
    public bool Request(Endpoint point, decimal? number, bool confirmed = false, Guid? message = null,
        int delayMs = 0)
    {
        lock (Gate)
        {
            Checks++;
            if (!Check()) return false;
            Guid id = message ?? Guid.NewGuid();
            if (id == Guid.Empty || _messages.Count >= TraceLimit || !_messages.Add(id))
                return Reject("重复消息、空身份或本次运行标识已满",point:point);
            if (!Catalog.Points.TryGetValue(point,out var p)) return Reject("对象已失效",point:point);
            PointValue? value;
            try
            {
                value = number is not decimal n ? null : p.Port != null ? Profiles.Spec(p.Port.Channel).Check(n) :
                    new(point.Dpt == "1.001" ? ValueKind.开关 : ValueKind.数值,n);
            }
            catch (InvalidDataException e) { return Reject(e.Message,point:point); }
            var request = Log(Source.用户操作,value == null ? Stage.主动读取 : Stage.控制请求,point,value,
                "人工请求",raw:number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "组读",id:id);
            _state[point] = State(point) with { Request = request };
            if (point.Physical && !confirmed) return Reject("未确认本次隔离操作",request);
            return Queue(request,point,null,_version,delayMs);
        }
    }

    private bool Usable(ActionItem item)
    {
        Checks++;
        var p = Catalog.Points[item.Point];
        var req = item.Request;
        if (Offline(p.Key) || !p.Owner.Enabled || (p.Key.Physical ? Mode == FleetMode.纯模拟 || _line == null : _sim == null))
            return Reject("离线、停用、纯模拟或只读接口",req);
        if (item.Expire <= Elapsed) return Reject("动作已过期，不重放",req);
        if (item.Map is Guid map)
        {
            if (Mode != FleetMode.混合 || !_maps.TryGetValue(map,out var r) || !r.Enabled ||
                !_grants.TryGetValue(map,out var current) || current.Version != item.Version || Offline(r.From) ||
                r.To != p.Key || Catalog.Problem(r) != "") return Reject("方向许可已变更",req);
            if (r.Flow == Flow.仅反馈) return true;
        }
        if (req.Value == null ? !p.Read : !p.Write && !(!p.Key.Physical && p.Report && item.Map == null))
            return Reject("对象不支持该操作",req);
        if (p.Key.Physical && req.Value is { } value &&
            !GroupDpt.TryEncodeWrite(p.Key.Dpt,value.Number,GroupDpt.Bits(p.Key.Dpt),out _))
            return Reject("组写值域或位宽错误",req);
        return true;
    }

    private bool Queue(Entry request, Endpoint point, Guid? map, long version, int delay)
    {
        if (delay is < 0 or > 30000 || _queue.Count >= QueueLimit)
            return Reject("延时非法或队列已满",request);
        var action = new ActionItem(request,point,map,version,Elapsed + delay,Elapsed + delay + ReadMs);
        if (!Usable(action)) return false;
        var waiting = Log(request.Source,Stage.待发送,point,request.Value,$"到期 +{action.Due} ms",request);
        _state[point] = State(point) with { Request = request, Pending = waiting };
        _queue.Add(action);
        return true;
    }

    private void Remove(ActionItem action)
    {
        _queue.Remove(action);
        var point = action.Point;
        var next = _queue.LastOrDefault(x => x.Point == point);
        _state[point] = State(point) with { Pending = next?.Request };
    }

    private void CancelWhere(Predicate<ActionItem> predicate, string reason)
    {
        foreach (var action in _queue.FindAll(predicate))
        {
            Remove(action);
            Cancelled++;
            Log(Source.系统,Stage.取消,action.Point,action.Request.Value,reason,action.Request,Quality.已取消);
        }
    }

    // 保留队首直到最后一刻。让出执行权期间可撤权、停止或切换工程，恢复后重新查验原动作。
    public async Task FlushAsync(CancellationToken token = default)
    {
        lock (Gate)
        {
            if (_flushing || !Check()) return;
            if (token.IsCancellationRequested) { Stop("用户取消"); return; }
            _flushing = true;
        }
        try
        {
            while (true)
            {
                ActionItem? item;
                lock (Gate)
                {
                    if (!Active || (item = _queue.Where(x => x.Due <= Elapsed).MinBy(x => x.Due)) == null) break;
                }
                if (BeforeDelivery != null) await BeforeDelivery();
                else await Task.Yield();
                lock (Gate)
                {
                    if (token.IsCancellationRequested) { Stop("用户取消"); break; }
                    if (!Check()) break;
                    if (!_queue.Contains(item)) continue;
                    Remove(item);
                    if (!Usable(item)) continue;
                    Deliver(item);
                }
            }
        }
        catch (Exception ex) { Stop("联动异常隔离 · " + ex.Message); throw; }
        finally { lock (Gate) _flushing = false; }
    }

    private void Deliver(ActionItem item)
    {
        var key = item.Point;
        var p = Catalog.Points[key];
        var request = item.Request;
        var value = request.Value;
        if (item.Map is Guid map && _maps[map].Flow == Flow.仅反馈)
        {
            var mirror = Log(Source.内部联动,Stage.反馈对照,key,value,"只做对照，不改模拟值",request);
            _state[key] = State(key) with { Mirror = mirror };
            return;
        }
        if (p.Port is { } port)
        {
            if (_roots.Count >= TraceLimit) { Stop("因果记录已满"); return; }
            var id = Guid.NewGuid();
            _roots.Add(id,new(request,item.Map != null,item.Version));
            PointValue? input;
            try { input = value == null ? null : Profiles.Spec(port.Channel).Check(value.Value.Number); }
            catch (InvalidDataException e) { Reject(e.Message,request); return; }
            _sim!.Submit(port.Id,port.Dpt,input,id);
            DrainSimulation();
            return;
        }

        if (value == null && State(key).Read == ReadStatus.等待) { Reject("已有读取等待响应",request); return; }
        var session = _line!.Session;
        var cmd = value == null ? new GroupCommand(session,Service.组读,key.Group) :
            new GroupCommand(session,Service.组写,key.Group,key.Dpt,value.Value.Number,GroupDpt.Bits(key.Dpt));
        var issue = SendPolicy.Validate(session,cmd,out _);
        if (issue != "") { Reject(issue,request); return; }
        var result = _line.Send(cmd);
        var sent = Log(Source.隔离替身,Stage.发送结果,key,value,result.Message,request,
            result.Submitted ? Quality.正常 : Quality.已拦截);
        var ack = result.ProtocolAck is bool yes ? Log(Source.隔离替身,Stage.通信确认,key,null,
            yes ? "替身协议确认" : "替身否认",sent,yes ? Quality.正常 : Quality.已拦截) : null;
        var state = State(key) with { Sent = sent, Confirmation = ack };
        if (value == null)
        {
            _reads.Remove(key);
            if (result.Submitted) _reads[key] = new(sent,Elapsed + ReadMs);
            state = state with { Read = result.Submitted ? ReadStatus.等待 : ReadStatus.无响应 };
            if (!result.Submitted) Log(Source.隔离替身,Stage.无响应,key,null,"未交付，不重发",sent,Quality.无响应);
        }
        else state = state with { Target = request };
        _state[key] = state;
    }

    private void Forward(Entry input, bool fromBus, long version)
    {
        if (Mode != FleetMode.混合) return;
        foreach (var route in _maps.Values.Where(x => x.From == input.Point && x.Enabled))
        {
            Checks++;
            if (fromBus && route.To.Physical)
            {
                Loops++;
                Reject("总线来源禁止经模拟链返回实物",input,route.To,route.Id);
                continue;
            }
            if (!_grants.TryGetValue(route.Id,out var grant) || grant.Version > version ||
                input.Point?.Physical == true && grant.Start.Before(input.Occurred,input.Capture))
            {
                Reject("该方向在输入时尚未授权",input,route.To,route.Id);
                continue;
            }
            var request = Log(Source.内部联动,Stage.控制请求,route.To,input.Value,route.Flow.ToString(),
                input,map:route.Id);
            Queue(request,route.To,route.Id,grant.Version,route.DelayMs);
        }
    }

    private void DrainSimulation()
    {
        while (_sim!.TryRead(out var next))
        {
            var e = next!;
            if (!_reader!.Accept(e)) { Stop("模拟事件身份或因果失效"); return; }
            if (!_roots.TryGetValue(e.Correlation,out var trace))
            {
                if (_roots.Count >= TraceLimit || e.Kind is not (EventKind.周期上报 or EventKind.周期变化 or EventKind.故障变化))
                { Stop("非预期模拟来源或追踪超限"); return; }
                _roots.Add(e.Correlation,trace = new(null,false,_version));
            }
            var p = Catalog.Ports[e.ObjectId].Key;
            var item = Log(Source.虚拟设备,Stage.模拟状态,p,e.Value,e.Kind.ToString(),trace.Parent,e.Quality,
                e.Trace,id:e.Correlation,occurred:e.Time,sim:e);
            if (e.Kind is EventKind.当前状态 or EventKind.模拟反馈 or EventKind.读取响应)
                _state[p] = State(p) with { Simulated = item, ValidUntil = e.ElapsedMs + ValidMs,
                    Health = e.Quality is Quality.正常 or Quality.过渡中 ? Health.在线 : Health.异常 };
            if (e.Kind == EventKind.模拟反馈 && e.Quality == Quality.正常 && e.ElapsedMs + ValidMs > Elapsed)
                Forward(item,trace.FromBus,trace.Version);
        }
    }
}
