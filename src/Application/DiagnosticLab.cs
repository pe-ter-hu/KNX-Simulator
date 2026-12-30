using System.Text;
using Knx.Projects;

namespace Knx.Application;

// 固定测试替身，无 ILinkProvider、网络、HID、工程写入或监视器发布入口。
public enum LabCase
{
    单设备, 无设备, 多个编程设备, 重复地址, 身份不全, 身份不符, 编程关闭,
    地址占用, 超时, 迟到, 重复响应, 乱序, 写前变化, 断线, 写后断线, 写入拒绝, 回读超时, 旧址冲突, 回读身份错误
}

public sealed class DiagnosticLab
{
    private readonly ProjectEditor _editor;
    private readonly string _products, _intent;
    private readonly Func<bool> _allowed;
    private readonly ProductPin? _pin;
    private readonly List<DeviceReading> _devices = [];
    private readonly List<string> _events = [];
    private readonly TimeProvider _clock;
    private long _request;
    private int _busy;
    private Guid _session = Guid.NewGuid();
    private bool _identified;
    private int _pendingNumber;
    public AddressReview Review { get; }
    public LabCase Scenario { get; }
    public int Writes { get; private set; }
    public int Reads { get; private set; }
    public DiagnosticState State { get; private set; } = DiagnosticState.未执行;
    public string LastResult { get; private set; } = "未执行";
    public string Report => "M12 本机模拟 · 实物状态未知 · 真实发送 0\n"+Review.Target+"\n"+
        $"情形 {Scenario} · 模拟查询 {Reads} · 模拟写入 {Writes}\n"+string.Join("\n",_events);
    public bool NeedsRecovery => _pendingNumber != 0 || File.Exists(_intent);

    public DiagnosticLab(ProjectEditor editor, Guid device, string products, string journal,
        Func<bool> allowed, LabCase scenario = LabCase.单设备, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _editor = editor;
        _products = products;
        _allowed = allowed;
        Scenario = scenario;
        var p = editor.Current ?? throw new InvalidOperationException("请打开工程。");
        _pin = ProductLibrary.Open(products).Binding(p, device);
        Review = new(p,device,_pin?.Key);
        _intent = Path.Combine(journal,$"{p.Data.Id:N}-{device:N}.pending");
        int old = Review.Device.Number;
        int other = old == 1 ? 2 : 1;
        if (scenario != LabCase.无设备)
            _devices.Add(new(old,scenario switch { LabCase.身份不全 => "", LabCase.身份不符 => "SIM-99", _ => "SIM-01" },
                scenario != LabCase.编程关闭));
        if (scenario is LabCase.多个编程设备 or LabCase.重复地址 or LabCase.地址占用)
            _devices.Add(new(scenario == LabCase.重复地址 ? old : other,"SIM-02",scenario == LabCase.多个编程设备));
        Log($"新模拟会话 {_session}，未查询。仅 SIM-01 是演练目标，接口 {Review.Line}.254。");
        if (NeedsRecovery) Finish(DiagnosticState.需要人工恢复,"发现未结案模拟记录，须人工检查。不会重放或恢复写入。");
    }

    private void Log(string text)
    {
        if (_events.Count >= 5000)
        {
            _events.RemoveRange(0,1000);
            _events.Insert(0,"早期模拟记录已截断。");
        }
        _events.Add($"{DateTimeOffset.UtcNow:O}  {text}");
    }
    private DiagnosticState Finish(DiagnosticState state,string reason)
    {
        State = state;
        LastResult = $"{state} · {reason}";
        Log(LastResult);
        return state;
    }

    private void EnsureCurrent()
    {
        if (!_allowed() || !ReferenceEquals(_editor.Current,Review.Snapshot))
            throw new InvalidOperationException("工程或工作区已变化，旧授权失效。");
    }

    private void CheckProduct()
    {
        if (ProductLibrary.Open(_products).Binding(Review.Snapshot,Review.Device.Id) != _pin)
            throw new InvalidOperationException("产品固定引用已变化。");
    }

    private bool Unique(string expected)
    {
        var active = _devices.Where(d => d.Programming).ToArray();
        return active.Length == 1 && active[0].Serial == "SIM-01" && expected == active[0].Serial &&
            active[0].Number == Review.Device.Number && _devices.Count(d => d.Number == active[0].Number) == 1 &&
            Review.ExpectedProduct == null && !Review.Imported && Review.Device.Model == "";
    }

    private void Preflight(int target,string serial)
    {
        Review.CheckDestination(target);
        if (!_identified || !Unique(serial))
            throw new InvalidOperationException("先核实唯一编程设备 SIM-01，型号、固定版本或导入来源无法由演练样本证明。");
        // 仅模拟器具备完整占址清单，不将无应答用作可写依据。
        if (_devices.Any(x => x.Number == target)) throw new InvalidOperationException("模拟线路地址冲突。");
        if (NeedsRecovery) throw new InvalidOperationException("存在未结案操作，先人工恢复。");
    }

    private sealed record Reply(Guid Session, long Sequence, int Address, DeviceReading[] Data);

    private async Task<DeviceReading[]> ReadAsync(int number, CancellationToken token, bool verify = false)
    {
        EnsureCurrent();
        token.ThrowIfCancellationRequested();
        var session = _session;
        long sequence = ++_request;
        Reads++;
        string address = number == 0 ? "模拟线路编程模式" : $"{Review.Line}.{number}";
        Log($"查询 #{sequence} {address}");
        long start = _clock.GetTimestamp();
        await Task.Delay(65,token);
        EnsureCurrent();
        if (Scenario == LabCase.断线 || verify && Scenario == LabCase.写后断线)
        {
            _session = Guid.NewGuid();
            _identified = false;
            throw new IOException($"模拟断线，重建会话 {_session}，旧请求失效。");
        }
        if (Scenario == LabCase.超时 || verify && Scenario == LabCase.回读超时)
            throw new TimeoutException("请求超时，设备状态未知。");
        var data = _devices.Where(d => number == 0 ? d.Programming : d.Number == number).ToArray();
        var reply = new Reply(session, Scenario == LabCase.乱序 ? sequence - 1 : sequence, number, data);
        var seen = new HashSet<long>();
        DeviceReading[]? accepted = null;
        foreach (var item in Scenario == LabCase.重复响应 ? new[]{reply,reply} : new[]{reply})
        {
            if (item.Session != _session || item.Sequence != sequence || item.Address != number ||
                Scenario == LabCase.迟到 || _clock.GetElapsedTime(start).TotalMilliseconds > 3000 || !seen.Add(item.Sequence))
            {
                Log($"忽略迟到、乱序或重复响应 #{item.Sequence}");
                continue;
            }
            accepted = item.Data;
            Log($"#{sequence} 响应 {accepted.Length} 台 "+string.Join(" / ",accepted.Select(d => d.Describe(Review.Line))));
        }
        return accepted ?? throw new TimeoutException("没有可关联的有效响应，不能判断离线。");
    }

    // 每次调用独立预览，确认回调没有可复用的授权令牌。调用方在同一 UI 上下文串行编辑工程。
    public async Task<DiagnosticState> RunAsync(DiagnosticRequest request, Func<string,bool> confirm,
        CancellationToken token = default, Action<int,int>? progress = null)
    {
        if (Interlocked.CompareExchange(ref _busy,1,0) != 0) return DiagnosticState.请求被拒绝;
        bool submitted = false;
        try
        {
            var step = request.Step;
            var session = _session;
            Log($"{request.Port} · {step} · 会话 {session}");
            string restriction = AddressReview.Restriction(request.Port);
            if (restriction != "") return Finish(DiagnosticState.接口不支持,restriction);
            if (!request.Authorized || !Enum.IsDefined(step))
                return Finish(DiagnosticState.请求被拒绝,"未授权当前工程模拟线路或操作未知。");
            EnsureCurrent();
            CheckProduct();
            int old = Review.Parse(Review.Original);
            int first = step == DiagnosticStep.线路扫描 ? Review.Parse(request.Start) : old;
            int last = step == DiagnosticStep.线路扫描 ? Review.Parse(request.End) : old;
            if (last < first) throw new InvalidOperationException("扫描起止顺序错误。");
            int target = 0;
            string scope = step switch
            {
                DiagnosticStep.编程模式 => $"仅 {Review.Line} 模拟线路，核对唯一目标",
                DiagnosticStep.恢复核对 => $"人工重识别模拟线路 {Review.Line}，不会恢复或重复写入",
                _ => $"{Review.Line}.{first} ～ {Review.Line}.{last}，并发 1，每次间隔至少 65 ms"
            };
            if (step == DiagnosticStep.写入模拟地址)
            {
                target = Review.Parse(request.NewAddress);
                Preflight(target,request.ExpectedSerial);
                scope = $"{Review.Original} → {request.NewAddress} · 唯一编程目标 SIM-01\n"+
                    "工程和模拟清单均无冲突。仅改变本次模拟状态，可能出现地址差异。\n"+
                    "若中断请核对新旧地址和身份，不重发、不反写。不会改动工程或实物。";
            }
            Log(scope);
            var deadline = new ManagementDeadline(_clock);
            void CheckPermit()
            {
                EnsureCurrent();
                CheckProduct();
                if (session != _session) throw new InvalidOperationException("会话变化，重新预览。");
                deadline.Check(token);
            }
            token.ThrowIfCancellationRequested();
            if (!confirm($"{Review.Target}\n本机模拟 · {step}\n{scope}"))
                return Finish(DiagnosticState.未执行,"确认已取消。");
            CheckPermit();
            if (step is DiagnosticStep.在线检查 or DiagnosticStep.线路扫描)
            {
                int found = 0, conflicts = 0;
                for (int number=first; number<=last; number++)
                {
                    var data = await ReadAsync(number,token);
                    found += data.Length;
                    if (data.Length > 1) conflicts++;
                    Log($"{Review.Line}.{number} · "+Review.Compare(number,data,request.ExpectedSerial));
                    progress?.Invoke(number-first+1,last-first+1);
                }
                return Finish(found == 0 ? DiagnosticState.未响应 : DiagnosticState.已响应,
                    $"查询 {last-first+1} 个地址，响应设备 {found}，冲突地址 {conflicts}。未响应不能证明离线。");
            }
            if (step == DiagnosticStep.恢复核对)
            {
                _identified = false;
                if (_pendingNumber == 0)
                    return Finish(NeedsRecovery ? DiagnosticState.需要人工恢复 : DiagnosticState.未执行,
                        NeedsRecovery ? $"上次会话已结束，模拟状态不可重建。人工检查并归档 {_intent}，禁止据此修改工程。" : "当前无待核对写入。");
                target = _pendingNumber;
            }
            else
            {
                if (step == DiagnosticStep.编程模式) _identified = false;
                var candidates = await ReadAsync(0,token);
                if (step == DiagnosticStep.编程模式)
                {
                    _identified = Unique(request.ExpectedSerial);
                    return Finish(candidates.Length == 0 ? DiagnosticState.未响应 :
                        _identified ? DiagnosticState.已响应 : DiagnosticState.状态未知,
                        _identified ? "唯一模拟目标 SIM-01 已核对。" :
                        $"编程模式 {candidates.Length} 台，身份、地址或产品依据不足，禁止写入。");
                }
                if (Scenario == LabCase.写前变化) _devices[0] = _devices[0] with { Programming=false };
                Preflight(target,request.ExpectedSerial);
                CheckPermit();
                _identified = false;
                if (Scenario == LabCase.写入拒绝) return Finish(DiagnosticState.执行失败,"替身明确拒绝，未交付。");
                Directory.CreateDirectory(Path.GetDirectoryName(_intent)!);
                using (var stream = new FileStream(_intent,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    stream.Write(Encoding.UTF8.GetBytes(Report+"\n模拟写入可能发生，需人工核对，不得重发。"));
                    stream.Flush(true);
                }
                try
                {
                    CheckPermit(); // 意图已落盘
                    var replacement = _devices[0] with { Number=target };
                    if (!Unique(request.ExpectedSerial) || !File.Exists(_intent))
                        throw new InvalidOperationException("目标或操作意图发生变化。");
                    CheckPermit(); // 最后可阻止模拟交付的位置
                    _devices[0] = replacement;
                    submitted = true;
                }
                finally
                {
                    // 仅归档本次完整写入且确定未交付的记录，归档失败仍按未决保护。
                    if (!submitted)
                    {
                        File.Move(_intent,_intent+"."+Guid.NewGuid().ToString("N")+".not-sent");
                        Log("本次未交付，原意图已另存为未发送记录。");
                    }
                }
                _pendingNumber = target;
                Writes++;
                if (Scenario == LabCase.旧址冲突) _devices.Add(new(old,"SIM-03",false));
                if (Scenario == LabCase.回读身份错误) _devices[0] = _devices[0] with { Serial="SIM-99" };
                Finish(DiagnosticState.可能已执行,"模拟已提交，等待新旧址与身份回读。");
                progress?.Invoke(1,3);
            }
            var after = await ReadAsync(target,token,true);
            progress?.Invoke(2,3);
            var before = await ReadAsync(old,token,true);
            token.ThrowIfCancellationRequested();
            CheckProduct();
            if (after is not [{ Serial:"SIM-01" }] || before.Length != 0 ||
                _devices.Count(d => d.Serial == "SIM-01") != 1)
                return Finish(DiagnosticState.需要人工恢复,"身份或新旧地址冲突，需重新识别，禁止自动重发。");
            File.Move(_intent,_intent+"."+Guid.NewGuid().ToString("N")+".verified");
            _pendingNumber = 0;
            progress?.Invoke(3,3);
            return Finish(DiagnosticState.回读确认成功,
                $"仅模拟 SIM-01，工程 {Review.Original} → 模拟 {Review.Line}.{target}，工程未修改，实物未知。");
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or
            UnauthorizedAccessException or TimeoutException or OperationCanceledException or ArgumentException)
        {
            _identified = false;
            if (submitted || request.Step == DiagnosticStep.恢复核对 && _pendingNumber != 0)
                return Finish(DiagnosticState.结果不确定,ex.Message+" 请人工重识别，禁止重发。");
            return Finish(ex switch
            {
                OperationCanceledException => DiagnosticState.用户取消,
                TimeoutException => DiagnosticState.通信超时,
                IOException => DiagnosticState.通信异常,
                _ => DiagnosticState.请求被拒绝
            },ex.Message);
        }
        finally { Volatile.Write(ref _busy,0); }
    }

    public void Export(string path)
    {
        if (!string.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅支持新建文本报告。");
        var temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,Report,Encoding.UTF8);
            File.Move(temp,path,false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
