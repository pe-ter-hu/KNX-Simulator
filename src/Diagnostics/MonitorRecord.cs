using Knx.Core.Contracts;

namespace Knx.Diagnostics;

public enum MonitorKind { Group, Bus }

public sealed record MonitorRecord(Frame Frame, SampleInterpretation Interpretation, MonitorKind Monitor,
    TimeSpan? PreviousGap)
{
    public Capture Capture => Frame.Capture;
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
    public string PhysicalAck => Frame.BusAck.Value == true ? "ACK" : Frame.BusAck.State.ToString();
    public string Confirmation => Frame.LinkConfirmation.Value.HasValue ? LinkResult : PhysicalAck;
    public string Repeat => Frame.Repeated.Value switch
    {
        true => "是", false => "否", null => Frame.Repeated.State.ToString()
    };
    public string BusIssue => Frame.LinkConfirmation.Value == false ? "否定确认" : Frame.Error;
    public string Issue => Monitor == MonitorKind.Group ? Interpretation.Issue : BusIssue;
    public bool Abnormal => Issue != "";
}

public sealed record RecordFilter(string Address = "", string Service = "", string Direction = "", string Keyword = "")
{
    public bool Matches(MonitorRecord row)
    {
        var address = Address.Trim();
        if (address != "" && row.Source != address && row.Target != address) return false;
        if (Service != "" && row.Frame.Service.ToString() != Service) return false;
        if (Direction != "" && row.Capture.Input.Direction.ToString() != Direction) return false;
        var keyword = Keyword.Trim();
        if (keyword == "") return true;
        var info = row.Interpretation;
        string[] terms = [row.Capture.Input.InputId, row.Source, row.Target, info.SourceName, info.TargetName,
            row.FrameType, row.Frame.Service.ToString(), row.Frame.RawHex, row.Confirmation, row.Issue,
            row.Capture.Input.CorrelationId, info.Note, info.Dpt, info.Value, row.Capture.Input.Direction.ToString()];
        return terms.Any(x => x.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }
}
