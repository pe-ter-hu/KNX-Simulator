using System.Collections.Immutable;

namespace Knx.Core.Contracts;

public enum Availability { 已提供, 不适用, 接口未提供, 解析失败, 可信度受限 }
public enum ParseStatus { 完整, 局部, 失败 }
public enum AddressKind { Unknown, Individual, Group, Broadcast }
public enum Priority { 系统, 正常, 紧急, 低 }
public enum Service { 组读, 组响应, 组写, 个体连接, 链路确认, 短确认, 解析失败, 其他 }
public enum FrameKind { Indication, Request, Confirmation, RawData, ShortAck, Invalid }

public readonly record struct Field<T>(T? Value, Availability State) where T : struct
{
    public string Text => Value?.ToString() ?? State.ToString();
    public bool Limited => State == Availability.可信度受限;
}

public sealed record Frame(Capture Capture, FrameKind Kind, Service Service, ParseStatus Status,
    Field<ushort> Source, Field<ushort> Destination, AddressKind AddressKind,
    Field<Priority> Priority, Field<byte> HopCount, Field<bool> Repeated,
    Field<bool> LinkConfirmation, Field<bool> BusAck, int? ControlOffset, int? DeclaredLength,
    ImmutableArray<byte> Apdu, string Error, string Reason, long T1)
{
    public bool IsGroup => Capture.Session.Capabilities.GroupReceive == Support.Yes
        && Status == ParseStatus.完整 && AddressKind == AddressKind.Group
        && Kind is FrameKind.Indication or FrameKind.Request
        && Service is Service.组读 or Service.组写 or Service.组响应;

    public string RawHex => Hex(Capture.Input.Bytes);
    public static string Hex(ImmutableArray<byte> bytes) => string.Join(" ", bytes.Select(x => x.ToString("X2")));
    public static string Individual(ushort value) => $"{value >> 12}.{(value >> 8) & 15}.{value & 255}";
    public static string Group(ushort value) => $"{value >> 11}/{(value >> 8) & 7}/{value & 255}";
}
