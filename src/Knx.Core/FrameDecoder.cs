using System.Buffers.Binary;
using System.Diagnostics;
using Knx.Core.Contracts;
using static Knx.Core.Contracts.Availability;

namespace Knx.Core;

// 链路层以外的字节仍保留在 Capture，字段偏移始终相对于完整交付。
public static class FrameDecoder
{
    public static Frame Decode(Capture capture) => Decode(capture,false);

    // 离线管理核验只复用链路结构校验，TPCI/APCI 由独立的管理解码器严格鉴别。
    internal static Frame DecodeManagement(Capture capture) => Decode(capture,true);

    private static Frame Decode(Capture capture,bool management)
    {
        bool online = capture.Session.Origin == Origin.Online;
        var raw = online ? capture.Input.Bytes.AsSpan(capture.LinkOffset, capture.LinkLength) : capture.Input.Bytes.AsSpan();
        bool link = capture.Input.Format != RawFormat.TP1;
        Field<bool> noAck = new(null, link ? 接口未提供 : 不适用);
        if (!link && raw.Length == 1 && raw[0] is 0xCC or 0x0C or 0xC0 or 0x00)
            return new(capture, FrameKind.ShortAck, Service.短确认, ParseStatus.完整,
                new(null, 不适用), new(null, 不适用), AddressKind.Unknown, new(null, 不适用),
                new(null, 不适用), new(null, 不适用), new(null, 不适用), new(raw[0] == 0xCC, 已提供),
                null, 1, [], "", "", Stopwatch.GetTimestamp());

        if (!link && (raw.IsEmpty || (raw[0] & 0xD3) != 0x90))
            return Failed(capture, new(null, 解析失败), "未知短帧或非 TP1 标准数据帧");
        if (link && raw.Length < 2) return Failed(capture, noAck, "链路头不足");
        var kind = !link ? FrameKind.RawData : raw[0] switch
        {
            0x29 => FrameKind.Indication,
            0x11 => FrameKind.Request,
            0x2E => FrameKind.Confirmation,
            _ => FrameKind.Invalid
        };
        if (kind == FrameKind.Invalid) return Failed(capture, noAck, "不支持的链路事件");

        if (online && capture.Input.Direction == Direction.RX && kind == FrameKind.Request)
            return Failed(capture, noAck, "收到非预期 L_Data.req");
        if (online && capture.Input.Direction == Direction.TX && kind == FrameKind.Indication)
            kind = FrameKind.Request; // 路由在线路上传递 L_Data.ind，本机交付仍为发送请求。

        int ctrl = link ? 2 + raw[1] : 0;
        if (ctrl >= raw.Length) return Failed(capture, noAck, "缺少控制字节");
        byte control = raw[ctrl];
        int src = link ? ctrl + 2 : 1;
        int routing = link ? ctrl + 1 : 5;
        int start = link ? ctrl + 7 : 6;
        bool header = raw.Length >= start;
        int? declared = header ? start + (link ? raw[start - 1] : raw[5] & 15) + 1 + (link ? 0 : 1) : null;
        string error = "", reason = "";
        if (!header || raw.Length != declared)
        {
            error = !header || raw.Length < declared ? "长度不足" : "长度超出";
            reason = header ? $"声明整帧 {declared} 字节，实收 {raw.Length} 字节" : "帧头不完整";
        }
        else if (link && (!ValidAdditionalInfo(raw[2..ctrl]) || (control & 0x40) != 0 ||
                 (raw[routing] & 15) != 0 || ((control & 0x80) != 0 && raw[start - 1] > 15)))
        {
            error = "链路格式错误";
            reason = "附加信息、保留位、帧格式或标准帧长度不合法";
        }
        else if (!link)
        {
            byte check = 0xFF;
            foreach (byte b in raw[..^1]) check ^= b;
            if (check != raw[^1])
            {
                error = "校验错误";
                reason = $"实收尾字节 {raw[^1]:X2}，计算值 {check:X2}";
            }
        }

        var addressKind = raw.Length <= routing ? AddressKind.Unknown :
            (raw[routing] & 0x80) == 0 ? AddressKind.Individual : AddressKind.Group;
        ushort? source = Address(raw, src), destination = Address(raw, src + 2);
        if (addressKind == AddressKind.Group && destination is 0) addressKind = AddressKind.Broadcast;
        var apdu = error.Length == 0 ? raw[start..(link ? raw.Length : raw.Length - 1)] : default;
        var service = Service.解析失败;
        if (error.Length == 0)
        {
            service = management ? Service.其他 : Identify(kind, addressKind, apdu);
            if (online)
            {
                if (service == Service.解析失败 && (addressKind != AddressKind.Group ||
                    (apdu.Length >= 2 && (apdu[0] != 0 || (apdu[1] & 0xC0) == 0xC0))))
                    service = Service.其他;
            }
            // 长负载与低六位嵌入值互斥。离线与在线使用相同的业务校验。
            if (apdu.Length < 2 && addressKind == AddressKind.Group ||
                apdu.Length > 2 && service is (Service.组写 or Service.组响应) && (apdu[1] & 0x3F) != 0)
                service = Service.解析失败;
            if (service == Service.解析失败)
            {
                error = "服务解析失败";
                reason = "无法确认服务或负载格式";
            }
        }

        bool valid = error.Length == 0;
        Availability state = valid ? 已提供 : 可信度受限;
        Field<bool> repeat = kind is FrameKind.Indication or FrameKind.RawData
            ? new((control & 0x20) == 0, state) : new(null, 不适用);
        Field<bool> confirmation = kind != FrameKind.Confirmation ? new(null, 不适用)
            : valid ? new((control & 1) == 0, 已提供) : new(null, 解析失败);
        return new(capture, valid ? kind : FrameKind.Invalid, service, valid ? ParseStatus.完整 : ParseStatus.局部,
            new(source, source.HasValue ? state : 解析失败), new(destination, destination.HasValue ? state : 解析失败),
            addressKind, new((Priority)((control >> 2) & 3), state),
            raw.Length > routing ? new((byte)((raw[routing] >> 4) & 7), state) : new(null, 解析失败),
            repeat, confirmation, noAck, capture.LinkOffset + ctrl, declared, [.. apdu], error, reason, Stopwatch.GetTimestamp());
    }

    private static bool ValidAdditionalInfo(ReadOnlySpan<byte> info)
    {
        while (!info.IsEmpty)
        {
            if (info.Length < 2 || info.Length < info[1] + 2) return false;
            info = info[(2 + info[1])..];
        }
        return true;
    }

    private static ushort? Address(ReadOnlySpan<byte> bytes, int offset) =>
        bytes.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]) : null;

    private static Service Identify(FrameKind kind, AddressKind address, ReadOnlySpan<byte> apdu)
    {
        if (kind == FrameKind.Confirmation) return Service.链路确认;
        if (address == AddressKind.Individual && apdu is [0x80]) return Service.个体连接;
        if (address != AddressKind.Group || apdu.Length < 2 || apdu[0] != 0) return Service.解析失败;
        return (apdu[1] & 0xC0) switch
        {
            0 when apdu is [0, 0] => Service.组读,
            0x40 => Service.组响应,
            0x80 => Service.组写,
            _ => Service.解析失败
        };
    }

    private static Frame Failed(Capture c, Field<bool> ack, string reason) =>
        new(c, FrameKind.Invalid, Service.解析失败, ParseStatus.失败, new(null, 解析失败), new(null, 解析失败),
            AddressKind.Unknown, new(null, 解析失败), new(null, 解析失败), new(null, 解析失败),
            new(null, 不适用), ack, null, null, [], "帧头错误", reason, Stopwatch.GetTimestamp());
}
