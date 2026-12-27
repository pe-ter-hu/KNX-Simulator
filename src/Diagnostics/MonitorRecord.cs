using Knx.Core.Contracts;

namespace Knx.Diagnostics;

public enum MonitorKind { Group, Bus }

public sealed record MonitorRecord(Frame Frame, SampleInterpretation Interpretation, MonitorKind Monitor,
    TimeSpan? PreviousGap)
{
    public Capture Capture => Frame.Capture;
    public Capture? Historical { get; init; }
    public bool PartialHistory { get; init; }
    public Capture Original => Historical ?? Capture;
    public string OriginalIssue { get; init; } = Monitor == MonitorKind.Group ? Interpretation.Issue : "";
    public string Source => Frame.Source.Value is ushort s ? Frame.Individual(s) : Frame.Source.Text;
    public string Target => Frame.Destination.Value is not ushort d ? Frame.Destination.Text :
        Frame.AddressKind switch
        {
            AddressKind.Group => Frame.Group(d),
            AddressKind.Individual => Frame.Individual(d),
            AddressKind.Broadcast => "广播",
            _ => "未知"
        };

    public string FrameType => Frame.Kind switch
    {
        FrameKind.Indication => "L_Data.ind",
        FrameKind.Request => "L_Data.req",
        FrameKind.Confirmation => "L_Data.con",
        FrameKind.RawData => "原始数据帧",
        FrameKind.ShortAck => "原始短帧",
        _ => "异常帧"
    };
    public string LinkResult => Frame.LinkConfirmation.Value switch
    {
        true => "链路肯定", false => "链路否定", null => Frame.LinkConfirmation.State.ToString()
    };
    public string PhysicalAck => Frame.Kind == FrameKind.ShortAck && Frame.BusAck.State == Availability.已提供
        ? Capture.Input.Bytes[Capture.LinkOffset] switch
        {
            0xCC => "ACK", 0x0C => "NAK", 0xC0 => "BUSY", 0x00 => "NAK + BUSY", _ => "解析失败"
        } : Frame.BusAck.State.ToString();
    public string Confirmation => Frame.LinkConfirmation.State != Availability.不适用 ? LinkResult : PhysicalAck;
    public string Repeat => Frame.Repeated.Value switch
    {
        true => "是", false => "否", null => Frame.Repeated.State.ToString()
    };
    public string BusIssue => Frame.LinkConfirmation.Value == false ? "否定确认" :
        Frame.BusAck.Value == false ? PhysicalAck : Frame.Error;
    public string Issue => Monitor == MonitorKind.Group ? Interpretation.Issue : BusIssue;
    public bool Abnormal => Issue != "";
}

public sealed record RecordFilter(string Address = "", string Service = "", string Direction = "", string Keyword = "")
{
    public string Type { get; init; } = "";
    public string Ack { get; init; } = "";
    public string Repeated { get; init; } = "";
    public bool ErrorsOnly { get; init; }
    internal bool IsEmpty => Type == "" && Ack == "" && Repeated == "" && !ErrorsOnly && Address == "" && Service == "" && Direction == "" && Keyword == "";

    public bool Matches(MonitorRecord row)
    {
        if (ErrorsOnly && !row.Abnormal || Type != "" && Type != row.FrameType ||
            Ack != "" && Ack != row.Confirmation || Repeated != "" && Repeated != (row.Frame.Repeated.Limited ? "可信度受限" : row.Repeat)) return false;
        var address = Address.Trim();
        if (address != "" && row.Source != address && row.Target != address) return false;
        if (Service != "" && row.Frame.Service.ToString() != Service) return false;
        if (Direction != "" && row.Capture.Input.Direction.ToString() != Direction) return false;
        var keyword = Keyword.Trim();
        if (keyword == "") return true;
        var info = row.Interpretation;
        var input = row.Capture.Input;
        // 搜索本页记录的字段。总线的 DPT 和值在捕获时按样例输入解释，禁止读取群组手选表。
        bool Has(string field) => field != "—" && field.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        return row.Monitor == MonitorKind.Bus && (Has(row.Frame.Reason) || Has(row.Original.Session.InterfaceId)
                || Has(row.Original.Session.SessionId.ToString()) || Has(input.Format.ToString())) ||
            Has(input.InputId) || Has(row.Source) || Has(row.Target) || Has(info.SourceName) ||
            Has(info.TargetName) || Has(info.Project?.Detail?.Objects ?? "") || Has(info.Project?.Name ?? "") || Has(row.FrameType) || Has(row.Frame.Service.ToString()) ||
            Has(row.Confirmation) || Has(row.Issue) || Has(input.CorrelationId) || Has(info.Note) ||
            Has(info.Dpt) || Has(info.Value) || Has(input.Direction.ToString()) || Has(row.Frame.RawHex);
    }
}
