using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using Knx.Events;

namespace Knx.Simulation;

public enum DeviceKind { 开关, 调光, 色温, RGB, 空调, 地暖, 新风, 温度, 湿度, 照度, 存在, 移动 }
public enum Channel { 电源, 亮度, 相对调光, 色温, RGB, 模式, 设定温度, 室温, 风速, 档位, 温度, 湿度, 照度, 存在, 移动 }
public enum Direction { 输入, 输出 }
public enum Failure { 正常, 无响应, 超时, 离线, 错误反馈, 状态不一致 }

public sealed record Port(Guid Id, int Number, string Name, Channel Channel, Direction Direction,
    string Dpt, string Group, Guid? ProjectGroup, decimal Initial)
{
    [JsonIgnore] public bool Writable => Direction == Direction.输入;
    [JsonIgnore] public string Capability => Writable ? "输入 · 写" : "输出 · 读 / 上报";
    [JsonIgnore] public string Hint => Profiles.Spec(Channel).Hint;
    [JsonIgnore] public string Label => $"{Number} · {Name}  {Dpt}  {Group}";
}

public sealed record Device(Guid Id, string Name, DeviceKind Kind, string Address, bool Enabled,
    int DelayMs, int TimeoutMs, int FadeMs, int PeriodMs, decimal Step, bool ReportChanges,
    Failure Fault, ImmutableArray<Port> Ports)
{
    [JsonIgnore] public string Label => $"{Address}   {Name} · {Kind}" + (Enabled ? "" : "（停用）");
    public Port Output(Channel channel) => Ports.Single(p => !p.Writable && p.Channel == channel);
    public Device Copy(string name, string address) => this with
    {
        Id = Guid.NewGuid(), Address = address, Name = name,
        Ports = [.. Ports.Select(p => p with { Id = Guid.NewGuid(), Group = "", ProjectGroup = null })]
    };
}

public sealed record Specification(string Dpt, ValueKind Kind, decimal Min, decimal Max, decimal Initial, string Hint)
{
    public PointValue Check(decimal value)
    {
        if (value < Min || value > Max || ((Kind != ValueKind.数值 || Dpt == "7.600") && value != decimal.Truncate(value))
            || (Dpt == "20.105" && value is not (0 or 1 or 3 or 9 or 14)))
            throw new InvalidDataException($"{Dpt} 值无效。{Hint}");
        return new(Kind, value);
    }

    public PointValue Parse(string input)
    {
        if (Kind == ValueKind.RGB && input.Length == 7 && input[0] == '#' &&
            int.TryParse(input.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color))
            return Check(color);
        if (!decimal.TryParse(input, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var value)) throw new InvalidDataException(Hint);
        return Check(value);
    }
}

public static class Profiles
{
    public static bool IsSensor(DeviceKind k) => k is DeviceKind.温度 or DeviceKind.湿度 or DeviceKind.照度 or DeviceKind.存在 or DeviceKind.移动;
    public static bool IsLight(DeviceKind k) => k is DeviceKind.调光 or DeviceKind.色温 or DeviceKind.RGB;

    public static Specification Spec(Channel c) => c switch
    {
        Channel.电源 or Channel.移动 => new("1.001", ValueKind.开关, 0, 1, 0, "0 关 / 1 开"),
        Channel.存在 => new("1.018", ValueKind.开关, 0, 1, 0, "0 无人 / 1 有人"),
        Channel.亮度 => new("5.001", ValueKind.数值, 0, 100, 0, "0～100 %"),
        Channel.相对调光 => new("3.007", ValueKind.相对步码, -7, 7, 0, "±1～7 增减步码（1 全程，2 半程），0 停止"),
        Channel.色温 => new("7.600", ValueKind.数值, 1000, 10000, 4000, "1000～10000 K，整数"),
        Channel.RGB => new("232.600", ValueKind.RGB, 0, 0xffffff, 0xffffff, "#RRGGBB 或 0～16777215"),
        Channel.设定温度 => new("9.001", ValueKind.数值, 5, 35, 22, "5～35 ℃"),
        Channel.温度 or Channel.室温 => new("9.001", ValueKind.数值, -50, 100, 20, "−50～100 ℃"),
        Channel.湿度 => new("9.007", ValueKind.数值, 0, 100, 50, "0～100 %"),
        Channel.照度 => new("9.004", ValueKind.数值, 0, 100000, 300, "0～100000 lx"),
        Channel.风速 or Channel.档位 => new("5.010", ValueKind.枚举, 0, 3, 0, "0 自动 / 1 低 / 2 中 / 3 高"),
        Channel.模式 => new("20.105", ValueKind.枚举, 0, 14, 0, "0 自动 / 1 制热 / 3 制冷 / 9 送风 / 14 除湿"),
        _ => throw new InvalidDataException("未知通道。")
    };

    public static Device Create(DeviceKind kind, string name, string address)
    {
        Channel[] channels = kind switch
        {
            DeviceKind.开关 => [Channel.电源],
            DeviceKind.调光 => [Channel.电源, Channel.亮度, Channel.相对调光],
            DeviceKind.色温 => [Channel.电源, Channel.亮度, Channel.相对调光, Channel.色温],
            DeviceKind.RGB => [Channel.电源, Channel.亮度, Channel.相对调光, Channel.色温, Channel.RGB],
            DeviceKind.空调 => [Channel.电源, Channel.模式, Channel.设定温度, Channel.室温, Channel.风速],
            DeviceKind.地暖 => [Channel.电源, Channel.设定温度],
            DeviceKind.新风 => [Channel.电源, Channel.档位],
            DeviceKind.温度 => [Channel.温度],
            DeviceKind.湿度 => [Channel.湿度],
            DeviceKind.照度 => [Channel.照度],
            DeviceKind.存在 => [Channel.存在],
            DeviceKind.移动 => [Channel.移动],
            _ => throw new InvalidDataException("未知设备类型。")
        };
        List<Port> ports = [];
        foreach (var channel in channels)
        {
            var spec = Spec(channel);
            void Add(Direction direction, string suffix) => ports.Add(new(Guid.NewGuid(), ports.Count, channel + suffix,
                channel, direction, spec.Dpt, "", null, spec.Initial));
            if (!IsSensor(kind) && channel != Channel.室温) Add(Direction.输入, "控制");
            if (channel != Channel.相对调光) Add(Direction.输出, "状态");
        }
        return new(Guid.NewGuid(), name, kind, address, true, 0, 3000, 0, 0, 0, true, Failure.正常, [.. ports]);
    }
}
