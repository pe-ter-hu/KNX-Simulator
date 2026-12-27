using Knx.Core;
using Knx.Core.Contracts;

namespace Knx.Diagnostics;

// 保留 M2 的样例入口。原始候选与解释一起冻结，手选和撤销不回读可变的工程资料。
public sealed record SampleInterpretation(string SourceName, string TargetName, string Dpt,
    string DptSource, string Value, string Issue, string Note)
{
    public string Candidates { get; init; } = "";
    public string IndexRevision { get; init; } = "";
    public string SentDpt { get; private init; } = "";
    public string Discrepancy => DptSource is "手选" or "本机写入" && Candidates != "" && Candidates != Dpt
        ? $"{DptSource} {Dpt}，索引{(Candidates.Contains('+') ? "冲突" : "不同")} {Candidates}" : "";

    public static SampleInterpretation From(Frame f, bool withIndex, string? manualOverride = null) =>
        FromIndex(f, withIndex ? GroupIndex.Sample : null, manualOverride);

    public static SampleInterpretation FromIndex(Frame f, GroupIndex? index, string? manualOverride = null)
    {
        var input = f.Capture.Input;
        var source = index != null && f.Source is { State: Availability.已提供, Value: ushort s }
            ? index.Source(s) : "—";
        string target = "—", candidates = "";
        if (index != null && f.Destination is { State: Availability.已提供, Value: ushort d }
            && f.AddressKind == AddressKind.Group)
        {
            target = index.Target(d);
            candidates = index == GroupIndex.Sample ? input.ProjectDpts : index.Candidates(d);
        }
        var note = f.Kind switch
        {
            FrameKind.Request when input.Direction == Direction.TX => f.Capture.Session.Origin == Origin.Online ? "本机发送请求" : "历史请求",
            FrameKind.Confirmation when f.LinkConfirmation.Value == false =>
                input.CorrelationId.Length == 0 ? "否定确认且无关联" : "否定确认",
            FrameKind.Confirmation => "无设备状态结论",
            FrameKind.ShortAck => "独立短帧",
            FrameKind.Indication when index == GroupIndex.Sample && target == "走廊状态" && input.CorrelationId == "" => "独立状态报文",
            _ => ""
        };
        var result = new SampleInterpretation(source, target, "", "", "", "", note)
            { Candidates = candidates, IndexRevision = index?.Revision ?? "" };
        return f.IsGroup ? result.Resolve(f, manualOverride) : result;
    }

    public SampleInterpretation ForGroup(Frame frame, string? manual, string sentDpt)
    {
        if (manual == null && sentDpt == "") return this;
        var row = sentDpt == "" ? this : this with { SentDpt = sentDpt };
        return row.Resolve(frame, manual);
    }

    internal SampleInterpretation Resolve(Frame frame, string? manualOverride, Origin? source = null)
    {
        var manual = manualOverride ?? (SentDpt != "" ? SentDpt : frame.Capture.Input.ManualDpt);
        string dpt = manual != "" ? manual : Candidates.Contains('+') ? "冲突" : Candidates;
        string origin = manualOverride == null && SentDpt != "" ? "本机写入" : manual != "" ? "手选" : Candidates == "" ? "无" :
            (source ?? frame.Capture.Session.Origin) == Origin.Offline ? "样例索引" : "工程索引";
        var (value, issue) = GroupDpt.Decode(frame, dpt);
        return this with { Dpt = dpt, DptSource = origin, Value = value, Issue = issue };
    }
}
