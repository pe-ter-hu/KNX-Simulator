using System.Diagnostics;
using System.Text;
using Knx.Core;
using Knx.Core.Contracts;
using static Knx.Core.ManagementCode;

namespace Knx.Application;

public sealed partial class OnlineWorkspace
{
    // 每次 ExecuteReadAsync 独占一份记录。迟到数据只能否定已有证据，不能替未完成的请求补答。
    private sealed class ReadEvidence(SessionReadPlan plan,StringBuilder log)
    {
        private readonly record struct Key(ManagementCode Code,ushort Source,byte Object,byte Pid,ushort Start);
        private readonly Dictionary<Key,(int Step,string Value)> _seen=[];
        private readonly long _start=Stopwatch.GetTimestamp();
        // 被动记录可先见页再见计数，汇总时仍要按实际计数逐项复核。
        private ManagementInspection.DirectoryEvidence? _directory=
            !plan.Loop && plan.Query==SessionQuery.设备与应用 ? new(64) : null;
        public void BeginPages(int size)=>_directory=new(size);
        private int _logged;
        private static Key Identity(ManagementPdu p)
        {
            var slot=p.Property.GetValueOrDefault();
            return new(p.Code,p.Code is 编程地址响应 or 序列地址响应?(ushort)0:p.Source,
                slot.Object,slot.Pid,slot.Start);
        }

        private bool Relevant(ManagementPdu p,ManagementPdu? request)
        {
            if(request!=null) return request.Code switch
            {
                描述读=>p.Code==描述响应 && p.Source==request.Destination,
                编程地址读=>p.Code==编程地址响应,
                序列地址读=>p.Code==序列地址响应,
                属性读=>p.Code==属性响应 && p.Source==request.Destination &&
                    p.Property!.Value with {Count=request.Property!.Value.Count}==request.Property,
                _=>false
            };
            return plan.Query switch
            {
                SessionQuery.描述符与同线范围=>p.Code==描述响应 && p.Source>=plan.First && p.Source<=plan.Last,
                SessionQuery.编程候选=>p.Code==编程地址响应,
                SessionQuery.序列号定位=>p.Code==序列地址响应,
                SessionQuery.设备与应用=>p.Source==plan.First && (p.Code==描述响应 ||
                    p.Code==属性响应 && p.Property is {Object:0,Pid:11 or 12 or 15 or 54 or 71} or {Pid:1 or 13}),
                _=>p.Code==描述响应 && (p.Source==plan.First || p.Source==plan.Last) ||
                    p.Code==序列地址响应 || p.Code==编程地址响应 && plan.Query==SessionQuery.改址前核对
            };
        }

        private void Trace(Capture c,int step,string detail)
        {
            if(++_logged>2048) throw new IOException("事务证据超过上限，停止核验。");
            var frame=ManagementEnvelope.Inspect(c);
            log.AppendLine($"步骤 {step} · {c.CapturedAt:O} #{c.Sequence} {detail} · {frame.Medium} · {frame.Broadcast} · {Convert.ToHexString(c.Input.Bytes.AsSpan())}");
        }

        public List<ManagementPdu> Decode(ReadWindow window,ManagementPdu? request,int step,bool historyOnly=false)
        {
            if(window.Overflow) throw new IOException("观察窗口超过 512 条，证据不完整。");
            var answers=new List<ManagementPdu>();
            List<(ManagementPdu Page,ulong Sequence)>? unexpected=null;
            int ignored=0;
            long now=Stopwatch.GetTimestamp();
            foreach(var c in window.Inputs)
            {
                if(c.T0<_start || c.T0>now || !ReferenceEquals(c.Session,plan.Link.Session)) continue;
                bool eligible=!historyOnly && window.InTime(c);
                // 被动观察到期后，已入队的目标反证仍要核对，不能把它当作本窗口内的肯定答复。
                if(!plan.Loop && !eligible && !historyOnly && _directory==null) continue;
                ManagementPdu p;
                try { p=ManagementCodec.ParseReceived(c); }
                catch(InvalidDataException)
                {
                    // 只将完整链路中可识别的目标属性头用于否决，绝不从损坏帧提取肯定数据。
                    if(ManagementCodec.RejectedProperty(c,plan.First,plan.Local) is {} slot &&
                        (eligible && request?.Property is {} asked && asked.Object==slot.Object && asked.Pid==slot.Pid ||
                        _seen.ContainsKey(new(属性响应,plan.First,slot.Object,slot.Pid,slot.Start)) ||
                        _directory!=null && slot is {Object:0,Pid:71}))
                    {
                        Trace(c,step,"属性结构异常");
                        throw new InvalidDataException("目标属性头或元素长度异常。");
                    }
                    ignored++;
                    continue;
                }
                if(p.Source==plan.Local) continue;
                // 占用是源地址反证，先于收件人过滤。其他收件人永远不能提供肯定应答。
                if(plan.Query is SessionQuery.改址前核对 or SessionQuery.改址后核对 &&
                    p.Source==(plan.Query==SessionQuery.改址前核对?plan.Last:plan.First) &&
                    p.Code is 断开 or 否认 or 确认 or 描述响应 or 属性响应 or 编程地址响应 or 序列地址响应)
                {
                    Trace(c,step,$"占用反证 {p.Code} {Frame.Individual(p.Source)} → {Frame.Individual(p.Destination)}");
                    throw new InvalidDataException($"{Frame.Individual(p.Source)} 存在响应，禁止继续。");
                }
                if(p.Sequence!=null || p.Destination!=0 && p.Destination!=plan.Local) continue;
                // 起始位置不是页的唯一标识。精确命中的请求才可采信，其他页只检查重叠。
                if(_directory!=null && p.Source==plan.First && p.Code==属性响应 &&
                    p.Property is {Object:0,Pid:71,Start:>0} page)
                {
                    bool accept=eligible && (!plan.Loop || request?.Property==page);
                    Trace(c,step,$"PID 71 起始 {page.Start} 数量 {page.Count} · "+(accept?"核对":"仅作反证"));
                    bool unseen=_directory.CheckPage(p,step,c.Sequence,accept);
                    if(accept && unseen) answers.Add(p);
                    else if(unseen && eligible && request?.Property is {Object:0,Pid:71,Start:>0})
                        (unexpected??=[]).Add((p,c.Sequence));
                    continue;
                }
                var key=Identity(p);
                var value=$"{p.Source:X4}/{p.Property?.Count}/{p.Hex}";
                bool current=eligible && Relevant(p,request);
                if(_seen.TryGetValue(key,out var first))
                {
                    Trace(c,step,$"{p.Code} · 对照步骤 {first.Step}");
                    if(value!=first.Value) throw new InvalidDataException($"步骤 {first.Step} 与 {step} 的 {p.Code} 证据冲突。");
                    if(p.Code==编程地址响应 && current)
                        throw new InvalidDataException("同一窗口多个编程应答，不能确认唯一设备。");
                    continue;
                }
                if(!current) continue;
                Trace(c,step,$"{p.Code} {Frame.Individual(p.Source)}");
                if(p.Property is {Count:0}) throw new InvalidDataException("属性拒绝或不可读取，权限未知。");
                if(request?.Property is {} expected && p.Property!=expected)
                    throw new InvalidDataException("属性返回计数不符。");
                if(p.Code is 编程地址响应 or 序列地址响应)
                {
                    ushort address=plan.Query==SessionQuery.改址后核对?plan.Last:plan.First;
                    if(p.Source!=address || p.Code==序列地址响应 && p.Hex[..12]!=plan.Serial)
                        throw new InvalidDataException("广播候选地址或序列身份不符。");
                    if(p.Code==序列地址响应)
                        log.AppendLine($"03DD · 普通广播 · 序列 {p.Hex[..12]} · 附加原值 {p.Hex[12..16]}（不按域或物理地址解释）");
                }
                if(!plan.Loop && _directory!=null && p.Property is {Object:0,Pid:71,Start:0})
                    _directory.ConfirmSize(ManagementInspection.DirectorySize(p));
                _seen.Add(key,(step,value));
                answers.Add(p);
            }
            // 短页可能比本步的正式页先到。保留两份原文和精确冲突位置，绝不借短页补缺。
            if(unexpected!=null)
            {
                foreach(var (page,sequence) in unexpected) _directory!.CheckPage(page,step,sequence,false);
                throw new InvalidDataException("对象表分页错位或含未请求元素。");
            }
            if(ignored!=0) log.AppendLine($"另有 {ignored} 条无效或不支持的指示，不能据此确认完整性。");
            return answers;
        }
    }
}
