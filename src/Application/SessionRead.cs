using System.Diagnostics;
using System.Text;
using Knx.Core;
using Knx.Core.Contracts;
using static Knx.Application.DiagnosticState;
using static Knx.Core.ManagementCode;

namespace Knx.Application;

public sealed partial class OnlineWorkspace
{
    private ReadWindow? _readWindow;

    // 只由原分发器在 _dispatch 内暂存引用。解析、文件访问、等待均在锁外。
    private sealed class ReadWindow(LinkStream link,ulong after,TimeSpan duration)
    {
        private readonly long _start=Stopwatch.GetTimestamp();
        public TimeSpan Remaining=>duration-Stopwatch.GetElapsedTime(_start);
        public List<Capture> Inputs { get; }=[];
        public bool Overflow { get; private set; }

        public void Observe(LinkStream stream,Frame frame)
        {
            var c=frame.Capture;
            if(!ReferenceEquals(stream,link) || c.Sequence<=after || c.T0<_start ||
                Stopwatch.GetElapsedTime(_start,c.T0)>=duration || c.Input.Direction!=Direction.RX ||
                frame.Kind!=FrameKind.Indication || frame.AddressKind==AddressKind.Group) return;
            if(Inputs.Count>=512) Overflow=true;
            else Inputs.Add(c);
        }

        public List<ManagementPdu> Decode(SessionReadPlan plan,ManagementPdu? request,StringBuilder log)
        {
            if(Overflow) throw new IOException("观察窗口超过 512 条，证据不完整。");
            var answers=new List<ManagementPdu>();
            int ignored=0;
            foreach(var c in Inputs)
            {
                ManagementPdu p;
                try { p=ManagementCodec.ParseReceived(c); }
                catch(InvalidDataException) { ignored++; continue; }
                if(p.Source==plan.Local || p.Destination!=0 && p.Destination!=plan.Local) continue;
                // 只作反证。断开、否认或另一服务的有效回包不能确认目标，但会否定“该址静默”。
                if(plan.Query is SessionQuery.改址前核对 or SessionQuery.改址后核对 &&
                    p.Source==(plan.Query==SessionQuery.改址前核对?plan.Last:plan.First) &&
                    p.Code is 断开 or 否认 or 确认 or 描述响应 or 属性响应 or 编程地址响应 or 序列地址响应)
                {
                    log.AppendLine($"{c.CapturedAt:O} #{c.Sequence} 占用反证 {p.Code} · {Convert.ToHexString(c.Input.Bytes.AsSpan())}");
                    throw new InvalidDataException($"{Frame.Individual(p.Source)} 存在响应，禁止继续。");
                }
                if(p.Sequence!=null) continue;
                bool include=request!=null ? request.Code switch
                {
                    描述读=>p.Code==描述响应 && p.Source==request.Destination,
                    编程地址读=>p.Code==编程地址响应,
                    序列地址读=>p.Code==序列地址响应,
                    属性读=>p.Code==属性响应 && p.Source==request.Destination &&
                        p.Property!.Value with {Count=request.Property!.Value.Count}==request.Property,
                    _=>false
                } : plan.Query switch
                {
                    SessionQuery.描述符与同线范围=>p.Code==描述响应 && p.Source>=plan.First && p.Source<=plan.Last,
                    SessionQuery.编程候选=>p.Code==编程地址响应,
                    SessionQuery.序列号定位=>p.Code==序列地址响应,
                    SessionQuery.设备与应用=>p.Source==plan.First && (p.Code==描述响应 ||
                        p.Code==属性响应 && p.Property is {Object:0,Pid:11 or 12 or 15 or 54 or 71} or {Pid:1 or 13}),
                    _=>p.Code==描述响应 && (p.Source==plan.First || p.Source==plan.Last) ||
                        p.Code==序列地址响应 || p.Code==编程地址响应 && plan.Query==SessionQuery.改址前核对
                };
                if(!include) continue;
                log.AppendLine($"{c.CapturedAt:O} #{c.Sequence} {p.Code} {Frame.Individual(p.Source)} · {Convert.ToHexString(c.Input.Bytes.AsSpan())}");
                if(p.Property is {Count:0}) throw new InvalidDataException("设备拒绝或属性不可用。");
                if(request?.Property is {} slot && p.Property!=slot) throw new InvalidDataException("属性返回计数不符。");
                answers.Add(p);
            }
            if(ignored!=0) log.AppendLine($"另有 {ignored} 条无效或不支持的指示，不能据此确认完整性。");
            return answers;
        }
    }

    public async Task<ManagementResult> ExecuteReadAsync(SessionReadPlan plan,bool confirmed,
        CancellationToken token=default,IProgress<string>? progress=null)
    {
        if(!ReferenceEquals(plan.Owner,this) || !plan.Consume()) return new(请求被拒绝,"工作区不符或预览已使用。",false);
        var log=new StringBuilder().AppendLine(plan.Preview);
        ManagementResult Finish(DiagnosticState state,string reason)=>new(state,
            log.AppendLine($"{DateTimeOffset.UtcNow:O} · {state} · {reason}").ToString(),false);
        if(!confirmed) return Finish(未执行,"未确认。");
        if(!_send.Wait(0)) return Finish(请求被拒绝,"链路事务忙，不排队。");
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,plan.Link.Lifetime);
        var ct=lifetime.Token;
        try
        {
            lock(_state) _activeManagement=lifetime;
            var evidence=new List<ManagementPdu>();
            int step=0;
            async Task<List<ManagementPdu>> Collect(byte[]? data)
            {
                GuardRead(plan,ct);
                var request=data==null?null:ManagementCodec.Parse(data);
                var label=$"步骤 {++step} · "+(data==null?"被动观察":Convert.ToHexString(data));
                log.AppendLine($"{DateTimeOffset.UtcNow:O} {label}");
                progress?.Report(label);
                ReadWindow? window=null;
                using var stage=CancellationTokenSource.CreateLinkedTokenSource(ct);
                stage.CancelAfter(TimeSpan.FromSeconds(5));
                void Open()
                {
                    GuardRead(plan,stage.Token);
                    lock(_dispatch)
                    {
                        CheckReadContext(plan,stage.Token);
                        _readWindow=window=new(plan.Link,plan.Link.LastSequence,
                            TimeSpan.FromMilliseconds(plan.Loop?100:3000));
                    }
                }
                try
                {
                    if(data==null) Open();
                    else
                    {
                        if(!plan.Loop || plan.Port is not IManagementReadLoop simulator ||
                            options.Kind is not (Transport.Usb or Transport.Tunneling) ||
                            request is not {Kind:FrameKind.Request,Source:0,Sequence:null,
                            Code:描述读 or 属性读 or 编程地址读 or 序列地址读})
                            throw new InvalidOperationException("仅回环可领取无连接只读请求。");
                        var permit=new AuthorizedFrame(plan.Link,()=>{ Open(); return [..data]; });
                        await simulator.EvaluateReadOnlyAsync(permit,stage.Token).WaitAsync(stage.Token).ConfigureAwait(false);
                        if(window==null) throw new IOException("回环未领取。");
                    }
                    while(window!.Remaining is {Ticks:>0} wait)
                        await Task.Delay(wait+TimeSpan.FromMilliseconds(1),stage.Token).ConfigureAwait(false);
                    lock(_dispatch) { Drain(plan.Link); _readWindow=null; }
                    GuardRead(plan,stage.Token);
                    var replies=window.Decode(plan,request,log);
                    if(replies.Count==0) log.AppendLine("窗口内无匹配响应。");
                    evidence.AddRange(replies);
                    return replies;
                }
                catch(OperationCanceledException) when(!ct.IsCancellationRequested)
                { throw new TimeoutException("读取步骤超时，未重发。"); }
                finally { stage.Cancel(); }
            }

            if(!plan.Loop) await Collect(null);
            else
            {
                ushort first=plan.First;
                switch(plan.Query)
                {
                    case SessionQuery.描述符与同线范围:
                        for(ushort n=first;n<=plan.Last;n++) await Collect(ManagementCodec.Descriptor(n));
                        break;
                    case SessionQuery.设备与应用:
                        await Collect(ManagementCodec.Descriptor(first));
                        foreach(byte pid in new byte[]{11,12,15,54})
                            await Collect(ManagementCodec.Property(first,new(0,pid)));
                        var count=await Collect(ManagementCodec.Property(first,new(0,71,0)));
                        if(count.Count==0) break;
                        int size=ManagementInspection.DirectorySize(count[0]);
                        for(ushort i=1;i<=size;i+=5)
                            await Collect(ManagementCodec.Property(first,new(0,71,i,(byte)Math.Min(5,size-i+1))));
                        byte index=ManagementInspection.ApplicationObject(evidence,0,new());
                        if(index==0) break;
                        var types=await Collect(ManagementCodec.Property(first,new(index,1)));
                        if(types.Count>0 && types.All(x=>x.Hex=="0003"))
                            await Collect(ManagementCodec.Property(first,new(index,13)));
                        break;
                    case SessionQuery.改址前核对:
                    case SessionQuery.改址后核对:
                        await Collect(ManagementCodec.Descriptor(first));
                        await Collect(ManagementCodec.Descriptor(plan.Last));
                        if(plan.Query==SessionQuery.改址前核对) await Collect(ManagementCodec.Programming());
                        goto case SessionQuery.序列号定位;
                    case SessionQuery.序列号定位:
                        await Collect(ManagementCodec.SerialAddress(Convert.FromHexString(plan.Serial)));
                        break;
                    case SessionQuery.编程候选: await Collect(ManagementCodec.Programming()); break;
                }
            }
            var outcome=AssessRead(plan,evidence,log);
            GuardRead(plan,ct);
            return Finish(outcome,"仅限本次观察，不能据此放行或结案。");
        }
        catch(Exception error)
        {
            return Finish(error switch
            {
                OperationCanceledException when token.IsCancellationRequested=>用户取消,
                OperationCanceledException when plan.Link.Lifetime.IsCancellationRequested=>通信异常,
                TimeoutException=>通信超时, IOException=>通信异常, _=>请求被拒绝
            },error.Message+" 不重发，请重新预览。");
        }
        finally
        {
            lock(_dispatch) _readWindow=null;
            lock(_state) _activeManagement=null;
            _send.Release();
        }
    }

    private static DiagnosticState AssessRead(SessionReadPlan plan,List<ManagementPdu> records,StringBuilder report)
    {
        var absent=plan.Loop?通信超时:状态未知;
        if(plan.Query is SessionQuery.改址前核对 or SessionQuery.改址后核对)
            report.AppendLine($"工程地址 {Frame.Individual(plan.First)} · 拟用地址 {Frame.Individual(plan.Last)} · "+
                "只读比较，不接触未决日志。无完整清单及独立回读时，必须人工核实。");
        var descriptors=records.Where(p=>p.Code==描述响应).ToLookup(p=>p.Source);
        foreach(var group in descriptors)
            if(group.Select(p=>p.Word).Distinct().Count()!=1) throw new InvalidDataException("同址 DD0 冲突。");
        if(plan.Query==SessionQuery.描述符与同线范围)
        {
            for(ushort n=plan.First;n<=plan.Last;n++)
                report.AppendLine($"{Frame.Individual(n)} · {plan.Review.Registration(n&255)} · "+
                    (descriptors[n].FirstOrDefault() is {} dd?$"DD0 {dd.Word:X4}":$"{absent}，不推定离线"));
            report.AppendLine($"有证据 {descriptors.Count}/{plan.Last-plan.First+1}，DD0 不能确认唯一身份。");
            return descriptors.Count==0?absent:已响应;
        }
        if(records.Count==0) return absent;
        if(plan.Query==SessionQuery.设备与应用)
        {
            ManagementInspection.Describe(records,plan.First,0,plan.Serial,plan.Review.ExpectedProduct,report);
            return 已响应;
        }
        bool post=plan.Query==SessionQuery.改址后核对;
        ushort expected=post?plan.Last:plan.First;
        bool address=post || plan.Query==SessionQuery.改址前核对;
        var program=records.Where(p=>p.Code==编程地址响应).ToArray();
        var serial=records.Where(p=>p.Code==序列地址响应).ToArray();
        if(program.Length>1 || program.Any(x=>x.Source!=expected))
            throw new InvalidDataException("编程候选不唯一或地址不符。");
        if(serial.Any(x=>x.Source!=expected || x.Hex[..12]!=plan.Serial) || serial.Select(x=>x.Hex).Distinct().Count()>1)
            throw new InvalidDataException("序列、地址或附加证据冲突。");
        if(!address)
        {
            report.AppendLine("仅为地址候选，未确认唯一身份。");
            return 已响应;
        }
        report.AppendLine($"目标 DD0 {descriptors.Contains(expected)} · 序列证据 {serial.Length} · 编程候选 {program.Length}。"+
            "另一地址静默不能证明空闲。保留原未决状态，须独立核实。");
        return 状态未知;
    }
}
