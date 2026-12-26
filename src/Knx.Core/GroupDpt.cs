using System.Collections.Immutable;
using System.Globalization;
using Knx.Core.Contracts;

namespace Knx.Core;

// 短值占 APDU 的低六位容器，语义位宽只能由明确的 DPT 决定。
public static class GroupDpt
{
    public static int? Bits(string? dpt) => dpt switch
    {
        "1.001" => 1,
        "5.001" or "5.010" => 8,
        _ => null
    };

    public static string Hint(string? dpt) => dpt switch
    {
        "1.001" => "开关，0 关或 1 开",
        "5.001" => "百分比，0～100",
        "5.010" => "计数，0～255 的整数",
        _ => "须明确选择支持的 DPT"
    };

    public static bool TryEncodeWrite(string? id, decimal value, int? bits, out ImmutableArray<byte> apdu)
    {
        apdu = [];
        if (bits == null || bits != Bits(id)) return false;
        switch (id)
        {
            case "1.001" when value is 0 or 1:
                apdu = [0, (byte)(0x80 | (int)value)];
                break;
            case "5.001" when value is >= 0 and <= 100:
                apdu = [0, 0x80, (byte)Math.Round(value * 255 / 100, MidpointRounding.AwayFromZero)];
                break;
            case "5.010" when value is >= 0 and <= 255 && value == decimal.Truncate(value):
                apdu = [0, 0x80, (byte)value];
                break;
            default:
                return false;
        }
        return true;
    }

    public static (string Value, string Issue) Decode(Frame frame, string id)
    {
        if (!frame.IsGroup) return ("", "无法确认群组业务");
        if (frame.Service == Service.组读) return ("无值", "");
        var a = frame.Apdu;
        if (a.Length == 2 && id == "1.001" && (a[1] & 0x3F) <= 1)
            return ((a[1] & 1) == 1 ? "开" : "关", "");
        if (a.Length == 3 && (a[1] & 0x3F) == 0)
        {
            if (id == "5.001") return ((a[2] * 100m / 255m).ToString("0.#", CultureInfo.InvariantCulture) + "%", "");
            if (id == "5.010") return (a[2].ToString(CultureInfo.InvariantCulture) + " 脉冲", "");
        }
        string issue = id switch
        {
            "" => "DPT缺失", "冲突" => "DPT冲突",
            _ => Bits(id) == null ? "DPT不支持" : "DPT位宽不符"
        };
        return ("HEX " + Frame.Hex(a.Length > 2 ? a[2..] : a), issue);
    }

    public static string RawValue(Frame frame)
    {
        if (!frame.IsGroup || frame.Service == Service.组读) return "无值";
        var apdu = frame.Apdu;
        return apdu.Length switch
        {
            2 => $"嵌入值 {apdu[1] & 63} (0x{apdu[1] & 63:X2})",
            3 => $"字节值 {apdu[2]} (0x{apdu[2]:X2})",
            _ => $"{apdu.Length - 2} 字节 · {Frame.Hex(apdu[2..])}"
        };
    }
}
