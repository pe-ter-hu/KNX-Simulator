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
    public string Time => Live ? Capture.CapturedAt.ToString("HH:mm:ss.fff") : DateTime.Today.Add(Capture.OriginalTime).ToString("HH:mm:ss.fff");
    public string Direction => !Live && Input.Direction == Core.Contracts.Direction.TX ? "TX 历史" : Input.Direction.ToString();
    public string Source => row.Source + (Frame.Source.Limited ? "*" : "");
    public string Target => row.Target + (Frame.Destination.Limited ? "*" : "");
    public string SourceName => Info.SourceName;
    public string TargetName => Info.TargetName;
    public string Service => Frame.Service.ToString();
    public string Dpt => Info.Dpt == "" ? "—" : Info.Dpt;
    public string Value => Info.Value + (Info.Issue == "" ? "" : " · " + Info.Issue.Replace("DPT", ""));
    public string Priority => Frame.Priority.Text;
    public string Hop => Frame.HopCount.Text;
    public string Apdu => Frame.Hex(Frame.Apdu);
    public string Interface => Live ? Capture.Session.InterfaceId : "离线 " + Capture.Session.InterfaceId;
    public string FrameType => row.FrameType;
    public string Repeat => row.Repeat + (Frame.Repeated.Limited ? "（受限）" : "");
    public string Confirmation => row.Confirmation;
    public int Length => Capture.RawLength;
    public string Reason => row.BusIssue == "" ? "接口未提供" : row.BusIssue;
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
            string dpt = IsGroup && Input.ProjectDpts != "" ? $"    索引候选 {Input.ProjectDpts}" : "";
            return $"{Input.Format} / {Length} 字节    {Capture.Session.Snapshot}{info}{id}{dpt}";
        }
    }
    public string BusEvidence
    {
        get
        {
            var control = Frame.ControlOffset is int offset ? $"偏移 {offset} 控制字节 {Input.Bytes[offset]:X2}" : "";
            string limit = Limit == "" ? "" : "  * 地址、优先级、路由及重复值可信度受限，仅供诊断。";
            return $"优先级 / 路由    {Priority} / {Hop}{Limit}    重复 {Repeat}    {control}\n" +
                   $"链路确认    {row.LinkResult}      物理 ACK    {row.PhysicalAck}{limit}";
        }
    }
    public string Trace => $"本地捕获 {Capture.CapturedAt:yyyy-MM-dd HH:mm:ss.fff zzz}    {Capture.Session.Origin} / {Capture.Session.Mode}\n" +
        $"单调时钟 {Capture.ClockId}    T0 {Capture.T0}    T1 {Frame.T1}    频率 {Capture.Frequency} Hz\n" +
        $"会话 {Capture.Session.SessionId}    序号 {Sequence}" +
        (Live ? $"    cEMI 偏移 {Capture.LinkOffset}，长度 {Capture.LinkLength} 字节" : $"    样例相对时间 +{Input.RelativeMs} ms");
}
