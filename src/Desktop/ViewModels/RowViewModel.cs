using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.ViewModels;

public sealed class RowViewModel(MonitorRecord row)
{
    private Frame Frame => row.Frame;
    private Capture Capture => row.Capture;
    private Sample Input => Capture.Input;
    private SampleInterpretation Info => row.Interpretation;
    private bool IsGroup => row.Monitor == MonitorKind.Group;
    private string Limit => Frame.Source.Limited || Frame.Priority.Limited ? "（受限）" : "";
    public MonitorRecord Record => row;
    public ulong Sequence => Capture.Sequence;
    private bool Live => Capture.Session.Origin == Origin.Online;
    public string Time => row.Original.Session.Origin == Origin.Online ? row.Original.CapturedAt.ToString("HH:mm:ss.fff") : DateTime.Today.Add(Capture.OriginalTime).ToString("HH:mm:ss.fff");
    public string Direction => Input.Direction == Core.Contracts.Direction.Unknown ? "未知" : !Live && Input.Direction == Core.Contracts.Direction.TX ? "TX 历史" : Input.Direction.ToString();
    public string Source => row.Source + (Frame.Source.Limited ? "*" : "");
    public string Target => row.Target + (Frame.Destination.Limited ? "*" : "");
    public string SourceName => Info.SourceName;
    public string TargetName => Info.TargetName;
    public string Service => Frame.Service.ToString();
    public string Dpt => Info.Dpt == "" ? "—" : Info.Dpt;
    public string Value => Info.Value + (Info.Issue == "" ? "" : " · " + Info.Issue.Replace("DPT", ""));
    public string SessionId => Capture.Session.SessionId.ToString();
    public string AddressType => (Frame.AddressKind switch
    {
        AddressKind.Group => "组地址", AddressKind.Individual => "个体地址", AddressKind.Broadcast => "广播",
        _ => Frame.Destination.State.ToString()
    }) + (Frame.Destination.Limited ? "*" : "");
    public string LinkResult => row.LinkResult;
    public string PhysicalAck => row.PhysicalAck;
    public string Priority => Frame.Priority.Text + (Frame.Priority.Limited ? "*" : "");
    public string Hop => Frame.HopCount.Text + (Frame.HopCount.Limited ? "*" : "");
    public string Apdu => Frame.Hex(Frame.Apdu);
    public string Interface => row.Historical != null ? "历史 " + row.Original.Session.InterfaceId : Live ? Capture.Session.InterfaceId : "离线 " + Capture.Session.InterfaceId;
    public string FrameType => row.FrameType;
    public string Repeat => row.Repeat + (Frame.Repeated.Limited ? "（受限）" : "");
    public string Confirmation => row.Confirmation;
    public int Length => Capture.RawLength;
    public string Reason => row.BusIssue != "" ? row.BusIssue :
        row.Original.Session.Capabilities.ErrorInfo == Support.Yes ? "未见异常" : "接口未提供";
    public string RawHex => Frame.RawHex;
    public bool Abnormal => row.Abnormal;
    public string Title => $"{Input.InputId}  /  {(IsGroup ? Service : FrameType)}     {Time}   {Direction}    {Source} → {Target}";
    public string Delta => row.PreviousGap is TimeSpan gap ? $"{gap.TotalMilliseconds:0.###} ms" : "—";
    public string Summary => IsGroup
        ? $"{TargetName}    {Info.DptSource} DPT {Dpt}    {Value}    与上条相差 {Delta}"
        : $"{Frame.Status}解析    {Service}    {row.BusIssue}   {Frame.Reason}    与上条相差 {Delta}";
    public string Evidence
    {
        get
        {
            string id = Input.CorrelationId == "" ? "" : $"    关联号 {Input.CorrelationId}";
            string info = Info.Note == "" ? "" : $"    {Info.Note}";
            if (Info.SentDpt != "") info += $"    本机编码 {Info.SentDpt}";
            if (Info.Project is { } p)
                info += $"    工程 {p.Name} · {p.Revision}    {SourceName} → {TargetName} {p.Detail?.Display}    {p.Detail?.Objects} {p.Detail?.Evidence} {p.Detail?.Problem}";
            string dpt = IsGroup && Info.Candidates != "" ? $"    索引候选 {Info.Candidates}" : "";
            return $"{Input.Format} / {Length} 字节    {Capture.Session.Snapshot}{info}{id}{dpt}";
        }
    }
    public string GroupEvidence
    {
        get
        {
            if (!IsGroup) return "";
            string bits = Frame.Service != Core.Contracts.Service.组读 && Info.Issue == "" &&
                GroupDpt.Bits(Info.Dpt) is int width ? $" · 语义位宽 {width}" : "";
            string index = Info.IndexRevision == "" ? "" : $" · 索引 {Info.IndexRevision}";
            string issue = Info.Discrepancy == "" ? "" : $"\n{Info.Discrepancy}";
            string role = Frame.Kind == FrameKind.Request ? "请求不代表设备执行" :
                Frame.Service == Core.Contracts.Service.组响应 ? "独立组响应，不推定与某次组读相关" : "接收指示";
            return $"APDU {Apdu} · {GroupDpt.RawValue(Frame)}{bits}{index}{issue}\n" +
                $"{FrameType} · {role} · 帧{Frame.Status} · 地址 {Frame.Source.State}/{Frame.Destination.State}\n" +
                $"优先级 {Priority} · 路由 {Hop} · 重复 {Repeat} · 控制偏移 {Frame.ControlOffset} · 声明长度 {Frame.DeclaredLength}\n" +
                $"链路确认 {row.LinkResult} · 物理 ACK {row.PhysicalAck} · 协议应答见会话诊断";
        }
    }
    public string BusEvidence
    {
        get
        {
            var control = Frame.ControlOffset is int offset ? $"偏移 {offset} 控制字节 {Input.Bytes[offset]:X2}" : "";
            string limit = Limit == "" ? "" : "  * 地址、优先级、路由及重复值可信度受限，仅供诊断。";
            return $"{AddressType} · 源 {Frame.Source.State} / 目标 {Frame.Destination.State} · 声明长度 {Frame.DeclaredLength?.ToString() ?? "—"}\n" +
                   $"优先级 / 路由    {Priority} / {Hop}{Limit}    重复 {Repeat}    {control}\n" +
                   $"链路确认    {row.LinkResult}      物理 ACK    {row.PhysicalAck}{limit}";
        }
    }
    public string Trace => (row.Historical is { } h ?
        $"回放会话 {SessionId} · #{Sequence} · {(row.PartialHistory ? "证据不完整" : "留存快照")} · 禁止发送\n原会话 {h.Session.SessionId} · {h.Session.Snapshot} · 原序号 {h.Sequence} · {h.Session.Origin}/{h.Session.Mode}\n" : "") +
        $"本地捕获 {Capture.CapturedAt:yyyy-MM-dd HH:mm:ss.fff zzz}    {Capture.Session.Origin} / {Capture.Session.Mode}\n" +
        $"单调时钟 {Capture.ClockId}    T0 {Capture.T0}    T1 {Frame.T1}    频率 {Capture.Frequency} Hz\n" +
        $"会话 {Capture.Session.SessionId}    序号 {Sequence}" +
        (row.Original.Session.Origin == Origin.Online ? $"    解析偏移 {Capture.LinkOffset}，长度 {Capture.LinkLength} 字节" : $"    样例相对时间 +{Input.RelativeMs} ms");
}
