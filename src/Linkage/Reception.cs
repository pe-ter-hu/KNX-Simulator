using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Events;

namespace Knx.Linkage;

public sealed partial class LinkageRun
{
    private sealed record ReadWindow(Entry Sent, long Until);
    private readonly Dictionary<Endpoint,ReadWindow> _reads = [];
    private ulong _lastCapture;
    private long _seenRows;

    // 按本次会话的捕获序号划分已入缓冲但尚未拉取的报文。相同时间戳仍能分清先后。
    private readonly record struct InputBoundary(DateTimeOffset Since, ulong Capture, long Event)
    {
        public bool Before(DateTimeOffset time, CaptureReference? capture) =>
            time < Since || capture?.Sequence <= Capture;
    }

    private bool TryBoundary(out InputBoundary start)
    {
        start = default;
        try
        {
            var through = _lastCapture;
            if (_boundary.Passive is { } feed)
            {
                var snapshot = feed.Snapshot();
                foreach (var row in snapshot.Retained)
                    if (ReferenceEquals(row.Capture.Session,feed.Session))
                        through = Math.Max(through,row.Capture.Sequence);
                if (!Check()) return false;
            }
            start = new(Now,through,Last?.Id.Sequence ?? 0);
            return true;
        }
        catch (Exception)
        {
            Reject("无法核实授权或恢复前的捕获范围");
            Stop(Reason);
            return false;
        }
    }

    public void Advance(int ms)
    {
        if (ms is < 0 or > 86400000) throw new ArgumentOutOfRangeException(nameof(ms));
        lock (Gate)
        {
            if (!Check()) return;
            try
            {
                Elapsed += ms;
                if (_sim != null)
                {
                    _sim.Advance(ms);
                    DrainSimulation();
                    if (!Active) return;
                }
                foreach (var (key,read) in _reads)
                {
                    if (read.Until > Elapsed || State(key).Read != ReadStatus.等待) continue;
                    _state[key] = State(key) with { Read = ReadStatus.超时 };
                    Log(Source.系统,Stage.超时,key,null,"未收到组响应，不重发",read.Sent,Quality.超时);
                }
                foreach (var (key,state) in _state.ToArray())
                {
                    if (state.ValidUntil is not long until || until > Elapsed) continue;
                    _state[key] = state with { Health = Health.过期, ValidUntil = null };
                    Log(Source.系统,Stage.过期,key,null,"只保留上次观测",state.Actual ?? state.Fixture ?? state.Simulated,Quality.超时);
                    CancelWhere(x => x.Map is Guid map && _maps[map].From == key,"来源过期");
                }
                if (_boundary.Passive is { } feed && Mode != FleetMode.纯模拟)
                {
                    var snap = feed.Snapshot();
                    var count = snap.Appended - _seenRows;
                    if (count < 0 || count > Math.Min(1024,snap.Retained.Count))
                    { Stop("群组历史被清除、覆盖或单批超限"); return; }
                    _seenRows = snap.Appended;
                    if (Check())
                        foreach (var row in snap.Retained.TakeLast((int)count))
                            Accept(row,feed.Session,Source.KNX接收,null);
                }
            }
            catch (Exception ex) { Stop("时钟或接收异常 · " + ex.Message); throw; }
        }
    }

    // 演练输入不接触在用接口。原始 cEMI 先由核心解码并进入替身独有的群组缓冲。
    public bool Inject(Guid run, byte[] cemi, DateTimeOffset? occurred = null, EventId? responseTo = null)
    {
        lock (Gate)
        {
            if (!Check() || Run != run || _line == null || Mode == FleetMode.纯模拟 || cemi.Length is 0 or > 256)
                return Reject("禁止旧实例、只读、纯模拟或超限输入");
            var row = _line.Receive(cemi,occurred ?? Now);
            if (row == null)
            {
                Log(Source.隔离替身,Stage.拦截,null,null,"非完整群组业务",quality:Quality.已拦截,raw:Convert.ToHexString(cemi));
                return Reject("非完整群组业务");
            }
            return Accept(row,_line.Session,Source.隔离替身,responseTo);
        }
    }

    public bool Replay(MonitorRecord row)
    {
        lock (Gate)
        {
            if (!Active) return false;
            Log(Source.离线回放,Stage.拦截,null,null,"历史只读",quality:Quality.已拦截,raw:row.Frame.RawHex,
                occurred:row.Original.CapturedAt);
            return false;
        }
    }

    private bool Accept(MonitorRecord row, Session expected, Source source, EventId? responseTo)
    {
        var f = row.Frame;
        var c = row.Capture;
        if (row.Monitor != MonitorKind.Group || row.Historical != null || !ReferenceEquals(c.Session,expected) ||
            expected is not { Origin: Origin.Online, Mode: Knx.Core.Contracts.Mode.Link } || c.Sequence <= _lastCapture)
            return Reject("旧连接、历史或重复捕获");
        _lastCapture = c.Sequence;
        if (c.Input.Direction != Direction.RX || !f.IsGroup || f.Kind != FrameKind.Indication ||
            f.Service is not (Service.组写 or Service.组响应) || f.Source is not { State: Availability.已提供, Value: ushort pa } ||
            f.Destination is not { State: Availability.已提供, Value: ushort ga } ||
            Catalog.Receivers.GetValueOrDefault((Frame.Individual(pa),Frame.Group(ga))) is not { Report: true } point)
            return Reject("无唯一设备与对象，或非接收反馈");
        var key = point.Key;
        var state = State(key);
        var last = state.Fixture ?? state.Actual;
        var read = f.Service == Service.组响应 ? _reads.GetValueOrDefault(key) : null;
        var capture = source == Source.KNX接收 ? new CaptureReference(expected.SessionId,c.Sequence) : null;
        Entry Receive(Stage stage, string result, PointValue? value, Quality quality, Entry? parent = null) =>
            Log(source,stage,key,value,result,parent,quality,f.RawHex,occurred:c.CapturedAt,capture:capture);
        if (Offline(key)) return Reject("设备离线",point:key);
        var ageMs = (Now - c.CapturedAt).TotalMilliseconds;
        if (c.CapturedAt < _start || ageMs < -1000 ||
            ageMs >= ValidMs || c.CapturedAt < last?.Occurred ||
            _recovered.TryGetValue(key.Device,out var resume) &&
                (resume.Before(c.CapturedAt,capture) || responseTo?.Sequence <= resume.Event) ||
            responseTo != null && c.CapturedAt < (read?.Sent ?? state.Target)?.Received ||
            responseTo != null && (responseTo.Value.Run != Run ||
                responseTo != (f.Service == Service.组响应 ? read?.Sent.Id : state.Target?.Id)))
        {
            Receive(Stage.乱序,"超期、旧命令或来源时间无效",null,Quality.已拦截);
            return false;
        }
        if (f.Repeated.Value == true || read != null && state.Read == ReadStatus.已响应)
        {
            Receive(Stage.重复响应,"重复标志或已完成读取",null,Quality.重复,read?.Sent);
            return false;
        }
        if (read != null && (Elapsed >= read.Until || c.CapturedAt < read.Sent.Received))
        {
            Receive(Stage.迟到响应,"读取窗口外",null,Quality.超时,read.Sent);
            return false;
        }
        if (GroupDpt.Decode(f,key.Dpt).Issue != "")
        {
            Receive(Stage.异常响应,"DPT 或位宽不符",null,Quality.错误反馈,read?.Sent);
            _state[key] = state with { Health = Health.异常, Read = read == null ? state.Read : ReadStatus.异常 };
            return false;
        }
        if (read != null && state.Read != ReadStatus.等待)
            return Reject("读取已结束",point:key);
        PointValue value = key.Dpt switch
        {
            "1.001" => new(ValueKind.开关,f.Apdu[1] & 1),
            "5.001" => new(ValueKind.数值,Math.Round(f.Apdu[2]*100m/255,1)),
            _ => new(ValueKind.数值,f.Apdu[2])
        };
        var parent = read?.Sent ?? (responseTo == null ? null : state.Target);
        var item = Receive(f.Service == Service.组响应 ? Stage.读取响应 : Stage.被动反馈,
            read == null ? "独立观测" : "读取窗口内响应",value,Quality.正常,parent);
        var age = Math.Max(0,(long)(Now - c.CapturedAt).TotalMilliseconds);
        _state[key] = state with { Actual = source == Source.KNX接收 ? item : null,
            Fixture = source == Source.隔离替身 ? item : null, Health = Health.在线, ValidUntil = Elapsed + ValidMs - age,
            Read = read == null ? state.Read : ReadStatus.已响应 };
        // 有明确关联的返回仅作观测。无因果信息的独立接收最多进入模拟域一次。
        if (parent?.Mapping != null) { Loops++; Reject("联动回送只记录",item); }
        else if (f.Service == Service.组写) Forward(item,true,_version);
        return true;
    }
}
