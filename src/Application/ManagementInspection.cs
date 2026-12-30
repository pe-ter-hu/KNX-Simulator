using System.Globalization;
using System.Text;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Core.ManagementCode;

namespace Knx.Application;

public enum InspectionTask { 在线检查与同线扫描, 编程模式, 设备信息, 序列号定位, 改址记录复核, 编号连接设备信息 }
public sealed record InspectionInput(IManagementFormat Format,InspectionTask Task,string Local,string End,
    string Serial,byte ApplicationIndex,byte Channel,byte RequestSequence,byte ResponseSequence,string Packets);
public sealed record InspectionResult(DiagnosticState State,string Report);

/// <summary>显式选择一份离线证据组。没有接口创建、发送、自动绑定或工程变更权限。</summary>
public sealed partial class ManagementInspection
{
    private readonly AddressReview _review;
    private readonly Func<bool> _current;
    public string Target=>_review.Target;
    public string Original=>_review.Original;

    public ManagementInspection(ProjectEditor editor,Guid device,string products,Func<bool> allowed)
    {
        var snapshot=editor.Current ?? throw new InvalidOperationException("没有打开的工程。");
        var pin=ProductLibrary.Open(products).Binding(snapshot,device);
        _review=new(snapshot,device,pin?.Key);
        _current=()=>allowed() && ReferenceEquals(snapshot,editor.Current) &&
            ProductLibrary.Open(products).Binding(snapshot,device)==pin;
    }

    public InspectionResult Inspect(InspectionInput input,CancellationToken token=default)
    {
        var report=new StringBuilder();
        report.AppendLine($"{DateTimeOffset.UtcNow:O} · 离线报文核验 · {input.Format.Name} · {input.Task}")
              .AppendLine(Target).AppendLine("仅核对所给记录。无法证明现场在线、地址空闲或物理写入成功。");
        bool recordedWrite=false;
        InspectionResult Finish(DiagnosticState state,string detail)
        {
            report.AppendLine($"{state} · {detail}").AppendLine("实物发送 0，工程变更 0。");
            return new(state,report.ToString());
        }
        try
        {
            Require(_current(),"工程、产品固定引用或工作区已变化。");
            token.ThrowIfCancellationRequested();
            int first=_review.Parse(Original);
            int last=input.Task is InspectionTask.在线检查与同线扫描 or InspectionTask.改址记录复核
                ? _review.Parse(input.End) : first;
            if(input.Task==InspectionTask.改址记录复核) _review.CheckDestination(last);
            else Require(last>=first,"范围不能倒置。");
            ushort old=_review.Snapshot.Address(_review.Device);
            ushort At(int number)=>(ushort)((old&0xff00)|number);
            ushort next=At(last);
            ushort local=At(_review.ParseLocal(input.Local));
            Require(local!=old && local!=next && !(input.Task==InspectionTask.在线检查与同线扫描 &&
                local>old && local<next),"范围包含接口自身。");
            byte[] serial=string.IsNullOrWhiteSpace(input.Serial) ? [] : Bytes(input.Serial);
            if(serial.Length!=0 || input.Task is InspectionTask.序列号定位 or InspectionTask.改址记录复核)
                ManagementCodec.CheckSerial(serial);
            string expected=Convert.ToHexString(serial);
            void ReportDevice(List<ManagementPdu> responses)
            {
                var summary=new StringBuilder();
                Describe(responses,old,input.ApplicationIndex,expected,_review.ExpectedProduct,summary);
                token.ThrowIfCancellationRequested();
                Require(_current(),"工程或固定引用已变化。");
                report.Append(summary);
            }
            report.AppendLine($"本地 {Frame.Individual(local)} · 工程设备 {Original} · 范围终点 {Frame.Individual(next)}");
            Require(input.Packets.Length<=200000,"输入超过 200000 字符。");
            byte tx=input.RequestSequence,rx=input.ResponseSequence;
            void Preview(byte[] request)
            {
                token.ThrowIfCancellationRequested();
                if (input.Format.IndicationsOnly) return;
                byte[] packet=input.Format.Wrap(request,input.Channel,tx++);
                report.AppendLine("请求预览 · "+Convert.ToHexString(packet));
            }
            if(input.Format.IndicationsOnly) report.AppendLine("仅解析路由指示，不构造主动请求。");
            switch(input.Task)
            {
                case InspectionTask.在线检查与同线扫描:
                    for(int n=first;n<=last;n++) Preview(ManagementCodec.Descriptor(At(n)));
                    break;
                case InspectionTask.编程模式: Preview(ManagementCodec.Programming()); break;
                case InspectionTask.序列号定位: Preview(ManagementCodec.SerialAddress(serial)); break;
                case InspectionTask.设备信息:
                    Preview(ManagementCodec.Descriptor(old));
                    foreach(byte pid in new byte[]{11,12,15,54}) Preview(ManagementCodec.Property(old,new(0,pid)));
                    if(input.ApplicationIndex==0) Preview(ManagementCodec.Property(old,new(0,71,0)));
                    else foreach(byte pid in new byte[]{1,13}) Preview(ManagementCodec.Property(old,new(input.ApplicationIndex,pid)));
                    break;
                case InspectionTask.编号连接设备信息:
                    Require(!input.Format.IndicationsOnly,"路由记录无法核对连接的两个方向。");
                    if(string.IsNullOrWhiteSpace(input.Packets))
                    {
                        Preview(new ManagementConnection(local,old).Open());
                        return Finish(DiagnosticState.未执行,"需提供连接、请求、双向确认、响应和断开记录。");
                    }
                    var connected=ReadConnection(input,local,old,token,report);
                    ReportDevice(connected);
                    return Finish(DiagnosticState.已响应,"完整编号记录核对结束，无法证明现场时限或设备状态。");
                case InspectionTask.改址记录复核:
                    Require(!input.Format.IndicationsOnly,"路由指示不能作为写入交付证明。");
                    report.AppendLine("只检查既有记录，不能申请发送。旧址无响应不证明空闲。");
                    break;
                default: throw new InvalidDataException("未知核验任务。");
            }
            var records=new List<ManagementPdu>();

            foreach(string line in input.Packets.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
            {
                token.ThrowIfCancellationRequested();
                Require(records.Count<512,"单批最多 512 条。");
                bool request=line.StartsWith(">",StringComparison.Ordinal);
                if(request && input.Task==InspectionTask.改址记录复核) recordedWrite=true;
                var raw=Bytes(request ? line[1..] : line);
                var data=input.Format.Unwrap(raw,input.Channel,request?tx++:rx++);
                var envelope=ManagementEnvelope.Inspect(data);
                report.AppendLine($"介质 {envelope.Medium} · {envelope.Broadcast} · 原始 {Convert.ToHexString(raw)}");
                var p=ManagementCodec.Parse(data);
                if(p.Code==序列地址响应) report.AppendLine($"03DD 附加原值 {p.Hex[12..16]}，不用于目标判定。");
                report.AppendLine($"记录 {records.Count+1} · {p.Code} · {Frame.Individual(p.Source)} → {Frame.Individual(p.Destination)} · {Convert.ToHexString(raw)}");
                if(request)
                {
                    Require(input.Task==InspectionTask.改址记录复核 && p.Kind==FrameKind.Request &&
                        p.Code is 地址写 or 序列地址写 && p.Source is 0,"仅允许复核记录中的单次改址请求。");
                    Require(!records.Any(x=>x.Kind==FrameKind.Request),"出现多个写请求，禁止据此重试。");
                    Require(data.AsSpan().SequenceEqual(ManagementCodec.AddressWrite(next,p.Code==地址写 ? [] : serial)),
                        "写入地址、服务、身份或请求格式与预览不符。");
                }
                else
                {
                    Require(p.Kind==FrameKind.Indication && p.Source!=local &&
                        (p.Destination==local || p.Destination==0),"响应方向或接收地址不符。");
                    Require((old>>8)==(p.Source>>8) && (p.Source&255) is >0 and <255,"响应超出所选线路或设备类型不支持。");
                    Require(p.Sequence==null,"编号应答必须使用关联的管理连接，不能当作无连接记录。");
                }
                records.Add(p);
            }
            Require(_current(),"工程或固定引用已变化。");
            if(records.Count==0) return Finish(DiagnosticState.未执行,"仅生成预览，尚无记录。");
            switch(input.Task)
            {
                case InspectionTask.在线检查与同线扫描:
                    Require(records.All(p=>p.Source>=old && p.Source<=next && p.Code==描述响应),"非 DD0 或不在预览范围内。");
                    int found=0;
                    for(int n=first;n<=last;n++)
                    {
                        var group=records.Where(p=>p.Source==At(n)).ToArray();
                        string address=Frame.Individual(At(n));
                        if(group.Length==0) { report.AppendLine(address+" · 无记录，状态未知");continue; }
                        Require(group.Select(p=>p.Word).Distinct().Count()==1,address+" · 描述符冲突。");
                        found++;
                        report.AppendLine($"{address} · DD0 {group[0].Word:X4} · 记录 {group.Length} · {_review.Registration(n)}");
                    }
                    return Finish(DiagnosticState.已响应,$"离线证据涉及 {found}/{last-first+1} 个地址，不能证明唯一身份。");
                case InspectionTask.编程模式:
                    Require(records.All(p=>p.Code==编程地址响应),"混入非编程地址响应。");
                    Require(records.Count==1,"多个编程应答，含同址重复时也无法确认唯一设备。");
                    Require(records[0].Source==old,"编程响应地址与工程目标不符。");
                    return Finish(DiagnosticState.已响应,"仅一条编程候选记录，仍需独立核对序列号。");
                case InspectionTask.设备信息:
                    ReportDevice(records);
                    return Finish(DiagnosticState.已响应,"仅对比有证据的字段，缺失字段未知，不自动绑定。");
                case InspectionTask.序列号定位:
                    Require(records.All(p=>Matches(p,expected) && p.Source==old),"序列号、地址或响应类型冲突。");
                    return Finish(DiagnosticState.已响应,"序列号与工程地址符合输入，未核实现场。");
                case InspectionTask.改址记录复核:
                    int write=records.FindIndex(p=>p.Kind==FrameKind.Request);
                    Require(write>=0,"缺少标有 > 的改址请求记录。");
                    var before=records.Take(write).ToArray();
                    var after=records.Skip(write+1).ToArray();
                    Require(before.Count(p=>p.Code==编程地址响应)==1 &&
                        before.Any(p=>Matches(p,expected)) &&
                        before.All(p=>p.Source==old && (p.Code==编程地址响应 || Matches(p,expected))),
                        "交付前唯一编程候选、旧址身份或新址占用证据异常。");
                    Require(after.Any(p=>Matches(p,expected)) && after.Any(p=>p.Code==描述响应) &&
                        after.All(p=>p.Source==next && (Matches(p,expected) || p.Code==描述响应)) &&
                        after.Where(p=>p.Code==描述响应).Select(p=>p.Word).Distinct().Count()==1,
                        "新址身份或描述回读缺失、旧址仍有响应或存在冲突。");
                    return Finish(DiagnosticState.结果不确定,"新址与身份回读记录相符，旧址空闲及记录完整性仍须独立核实。禁止重发。");
            }
            throw new InvalidDataException("未知服务。");
        }
        catch(Exception e) when (e is InvalidDataException or FormatException or InvalidOperationException or
            ArgumentException or OperationCanceledException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return Finish(recordedWrite ? DiagnosticState.结果不确定 :
                e is OperationCanceledException ? DiagnosticState.用户取消 : DiagnosticState.请求被拒绝,
                e.Message+" 保留原始记录，重新核实，禁止自动重试。");
        }
    }

    private static List<ManagementPdu> ReadConnection(InspectionInput input,ushort local,ushort device,
        CancellationToken token,StringBuilder report)
    {
        var link=new ManagementConnection(local,device);
        byte tx=input.RequestSequence,rx=input.ResponseSequence;
        var results=new List<ManagementPdu>();
        byte[]? control=link.Open();
        int count=0;
        bool closed=false;
        foreach(string line in input.Packets.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            token.ThrowIfCancellationRequested();
            Require(!closed && ++count<=512,"断开后还有记录或超出 512 条。");
            bool outgoing=line.StartsWith(">",StringComparison.Ordinal);
            var packet=Bytes(outgoing ? line[1..] : line);
            byte seq=outgoing?tx++:rx++;
            var data=input.Format.Unwrap(packet,input.Channel,seq);
            var p=ManagementCodec.Parse(data);
            report.AppendLine($"{count} · {(outgoing?"发":"收")} · {p.Code} · {Convert.ToHexString(packet)}");
            if(outgoing)
            {
                var request=control ?? (p.Code switch
                {
                    描述读=>link.Read(),
                    属性读=>link.Read(p.Property),
                    断开 when !link.AwaitingAck && !link.AwaitingResponse=>link.Close(),
                    _=>throw new InvalidDataException("需要与当前步骤相符的只读请求。")
                });
                Require(input.Format.Wrap(request,input.Channel,seq).AsSpan().SequenceEqual(packet),
                    "连接请求、目标、编号或传输确认与记录不符。");
                control=null;
                closed=!link.Active;
            }
            else
            {
                Require(control==null || (count>1 && p.Code==确认),"缺少本地连接或传输确认记录。");
                var answer=link.Receive(data);
                if(answer.Control!=null)
                {
                    Require(ManagementCodec.Parse(answer.Control).Code==确认,"编号应答乱序。");
                    control=answer.Control;
                }
                if(answer.Response!=null) results.Add(answer.Response);
            }
        }
        Require(closed && results.Count>0,"编号连接不完整或仅确认而无设备应答。");
        return results;
    }

    private static byte[] Bytes(string text)
    {
        string compact=text.Trim().Replace(" ","").Replace("\t","");
        Require(compact.Length is >0 and <=526,"单条报文长度越界。");
        return Convert.FromHexString(compact);
    }

    private static bool Matches(ManagementPdu p,string serial) => p.Code==序列地址响应 && p.Hex[..12]==serial;
    private static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    internal static void Describe(List<ManagementPdu> records,ushort device,byte index,string expected,
        ProductKey? product,StringBuilder report)
    {
        Require(records.All(p=>p.Source==device),"非目标设备。");
        index=ApplicationObject(records,index,report);
        var fields=new Dictionary<(byte,byte),string>();
        foreach(var p in records)
        {
            if (p.Code==描述响应)
            {
                Require(fields.TryAdd((0,0),p.Hex) || fields[(0,0)]==p.Hex,"描述符冲突。");
                continue;
            }
            if(p.Code==属性响应 && p.Property is {Object:0,Pid:71}) continue;
            Require(p.Code==属性响应 && p.Property is {Start:1,Count:1},"属性拒绝、起始索引或元素数不匹配。");
            var slot=p.Property!.Value;
            int length=(slot.Object,slot.Pid) switch
            {
                (0,11)=>6,(0,12)=>2,(0,15)=>10,(0,54)=>1,
                (_,1) when index!=0 && slot.Object==index=>2,(_,13) when index!=0 && slot.Object==index=>5,_=>-1
            };
            Require(p.Data.Length==length,"属性对象、编号或数据长度不符。");
            var key=(slot.Object,slot.Pid);
            Require(fields.TryAdd(key,p.Hex) || fields[key]==p.Hex,"同属性应答冲突。");
        }
        string Get(byte obj,byte pid)=>fields.GetValueOrDefault((obj,pid),"未知");
        string serial=Get(0,11),maker=Get(0,12),mode=Get(0,54),app=Get(index,13);
        if(serial!="未知") ManagementCodec.CheckSerial(Convert.FromHexString(serial));
        Require(expected=="" || serial==expected,"设备序列号不符或缺失。");
        Require(mode is "未知" or "00" or "01","编程模式保留位异常。");
        report.AppendLine($"DD0 {Get(0,0)} · 序列号 {serial} · 厂家代码 {maker} · 订货信息原值 {Get(0,15)} · 编程模式 {mode}");
        if(product!=null && maker!="未知") Require(product.Maker.Equals("M-"+maker,StringComparison.OrdinalIgnoreCase),"固定产品厂家不符。");
        if(Get(index,1)!="未知") Require(Get(index,1)=="0003","应用对象类型不符。");
        if(app=="未知") {report.AppendLine("应用与版本未知。");return;}
        Require(Get(index,1)=="0003","缺少应用程序对象类型 3 的证明。");
        byte version=byte.Parse(app[8..],NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        if(product!=null)
        {
            string prefix=$"M-{app[..4]}_A-{app[4..8]}-";
            Require(product.Application.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) &&
                product.Version==version,"固定应用标识或版本不符。");
            report.AppendLine("固定应用号与版本相符，硬件版本和来源仍需另核。");
        }
        report.AppendLine($"应用厂家 {app[..4]} · 应用号 {app[4..8]} · 版本 {version}（{version>>4}.{version&15}）");
    }
}
