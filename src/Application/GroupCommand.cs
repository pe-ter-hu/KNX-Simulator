using System.Collections.Immutable;
using System.Globalization;
using Knx.Core.Contracts;

namespace Knx.Application;

// 仅供 M3 显式的单次链路收发。没有定时发送、响应生成或重放入口。
public sealed record GroupCommand(Session Expected, Service Service, string Target,
    string Dpt = "", decimal? Value = null, int? Bits = null);

public static class SendPolicy
{
    public static string Validate(Session? current, GroupCommand command, out ImmutableArray<byte> bytes)
    {
        bytes = [];
        if (current is not { Origin: Origin.Online, Mode: Mode.Link } ||
            !ReferenceEquals(current, command.Expected)) return "当前不是该命令的在线链路会话。";
        var cap = current.Capabilities;
        if (cap.LinkFrames != Support.Yes || cap.ExclusiveRequired != Support.No)
            return "未确认链路发送模式。";
        if (!TryAddress(command.Target, out ushort target)) return "组地址应为主/中/子三级，禁止广播。";

        byte[] apdu;
        if (command.Service == Service.组读)
        {
            if (cap.GroupRead != Support.Yes || command.Dpt != "" || command.Value != null || command.Bits != null)
                return "不具备读取能力或组读附带了写入参数。";
            apdu = [0, 0];
        }
        else if (command.Service == Service.组写)
        {
            if (cap.GroupWrite != Support.Yes || command.Value is not decimal value)
                return "不具备写入能力或未指定写值。";
            if (command.Dpt == "1.001" && command.Bits == 1 && value is 0 or 1)
                apdu = [0, (byte)(0x80 + (int)value)];
            else if (command.Dpt == "5.001" && command.Bits == 8 && value is >= 0 and <= 100)
                apdu = [0, 0x80, (byte)Math.Round(value * 255 / 100, MidpointRounding.AwayFromZero)];
            else return "DPT、位宽或值域不符。仅允许 1.001 一位 0/1 或 5.001 八位 0～100%。";
        }
        else return "只允许显式单次组读或组写。";
        bytes = [0x11, 0, 0xBC, 0xE0, 0, 0, (byte)(target >> 8), (byte)target, (byte)(apdu.Length - 1), .. apdu];
        return "";
    }

    private static bool TryAddress(string? input, out ushort address)
    {
        address = 0;
        if (input?.Split('/') is not [var main, var middle, var sub]) return false;
        static bool Part(string text, byte max, out byte result) =>
            byte.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out result)
            && text == result.ToString(CultureInfo.InvariantCulture) && result <= max;
        if (!Part(main, 31, out byte a) || !Part(middle, 7, out byte b) || !Part(sub, 255, out byte c))
            return false;
        address = (ushort)(a << 11 | b << 8 | c);
        return address != 0;
    }
}
