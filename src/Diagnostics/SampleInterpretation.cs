using System.Globalization;
using Knx.Core.Contracts;

namespace Knx.Diagnostics;

// 样例只读索引。名称与 DPT 都不参与帧结构、服务或分发判定。
public sealed record SampleInterpretation(string SourceName, string TargetName, string Dpt,
    string DptSource, string Value, string Issue, string Note)
{
    private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["1.1.1"] = "墙面面板", ["1.1.2"] = "执行器", ["1.1.3"] = "调光面板",
        ["1.1.10"] = "本地接口", ["1/2/3"] = "走廊开关", ["1/2/4"] = "走廊亮度", ["1/2/9"] = "走廊状态"
    };

    public static SampleInterpretation From(Frame f, bool withIndex, string? manualOverride = null)
    {
        var input = f.Capture.Input;
        // 受限头字段保留数字供诊断，不作为名称索引的证据。
        string source = f.Source is { State: Availability.已提供, Value: ushort s } ? Frame.Individual(s) : "";
        string target = f.Destination is { State: Availability.已提供, Value: ushort d }
            && f.AddressKind == AddressKind.Group ? Frame.Group(d) : "";
        string Name(string address) => withIndex ? Names.GetValueOrDefault(address, "—") : "—";
        var note = f.Kind switch
        {
            FrameKind.Request when input.Direction == Direction.TX => f.Capture.Session.Origin == Origin.Online ? "本机发送请求" : "历史请求",
            FrameKind.Confirmation when f.LinkConfirmation.Value == false =>
                input.CorrelationId.Length == 0 ? "否定确认且无关联" : "否定确认",
            FrameKind.Confirmation => "无设备状态结论",
            FrameKind.ShortAck => "独立短帧",
            FrameKind.Indication when Name(target) == "走廊状态" && input.CorrelationId == "" => "独立状态报文",
            _ => ""
        };

        string value = "", issue = "", dpt = "", origin = "";
        if (f.IsGroup)
        {
            string manual = manualOverride ?? input.ManualDpt;
            string candidates = withIndex ? input.ProjectDpts : "";
            bool conflict = candidates.Contains('+');
            dpt = manual != "" ? manual : conflict ? "冲突" : candidates;
            origin = manual != "" ? "手选" : candidates != "" ? "样例索引" : "无";
            if (f.Service == Service.组读) value = "无值";
            else
            {
                var a = f.Apdu;
                (value, issue) = dpt switch
                {
                    "" => ("", "DPT缺失"),
                    "冲突" => ("", "DPT冲突"),
                    "1.001" when a.Length == 2 && (a[1] & 0x3F) <= 1 =>
                        ((a[1] & 1) == 1 ? "开" : "关", ""),
                    "5.001" when a.Length == 3 && (a[1] & 0x3F) == 0 =>
                        ((a[2] * 100m / 255m).ToString("0.#", CultureInfo.InvariantCulture) + "%", ""),
                    "1.001" or "5.001" => ("", "DPT位宽不符"),
                    _ => ("", "DPT不支持")
                };
                if (issue != "") value = "HEX " + Frame.Hex(a.Length > 2 ? a[2..] : a);
            }
        }
        return new(Name(source), Name(target), dpt, origin, value, issue, note);
    }
}
