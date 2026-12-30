using System.Buffers.Binary;
using System.Collections.Immutable;
using Knx.Core.Contracts;

namespace Knx.Core;

// 只负责字节转换。生成的 cEMI 没有 AuthorizedFrame 的发送资格。
public enum ManagementCode
{
    地址写=0x0c0, 编程地址读=0x100, 编程地址响应=0x140, 描述读=0x300, 描述响应=0x340,
    属性读=0x3d5, 属性响应=0x3d6, 序列地址读=0x3dc, 序列地址响应=0x3dd, 序列地址写=0x3de,
    连接=0x1000, 断开, 确认, 否认
}

public readonly record struct PropertySlot(byte Object,byte Pid,ushort Start=1,byte Count=1);

public sealed record ManagementPdu(ManagementCode Code,ushort Source,ushort Destination,
    byte? Sequence,PropertySlot? Property,ImmutableArray<byte> Data,FrameKind Kind)
{
    public string Hex => Convert.ToHexString(Data.AsSpan());
    public ushort Word => Data.Length==2 ? BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan()) :
        throw new InvalidDataException("字段并非双字节。");
}

// 仅支持普通广播和标准帧的明确子集。参考资料、字段范围及拒绝项见 docs/m12/PROTOCOL.md。
public static class ManagementCodec
{
    private static void Require(bool ok,string why)
    {
        if(!ok) throw new InvalidDataException(why);
    }

    public static byte[] Descriptor(ushort device,byte? sequence=null) => Request(device,[3,0],sequence);
    public static byte[] Programming() => Request(0,[1,0],null);
    public static byte[] Property(ushort device,PropertySlot slot,byte? sequence=null)
    {
        Require(slot.Pid!=0 && slot.Start<=4095 && slot.Count is >0 and <=15 &&
            slot.Start+slot.Count<=4096 && (slot.Start!=0 || slot.Count==1),"属性索引或数量越界。");
        return Request(device,[3,0xd5,slot.Object,slot.Pid,(byte)(slot.Count<<4 | slot.Start>>8),(byte)slot.Start],sequence);
    }

    public static byte[] SerialAddress(ReadOnlySpan<byte> serial)
    {
        CheckSerial(serial);
        return Request(0,[3,0xdc,..serial],null);
    }

    public static void CheckSerial(ReadOnlySpan<byte> serial) =>
        Require(serial.Length==6 && serial.ContainsAnyExcept((byte)0) && serial.ContainsAnyExcept((byte)255),
            "需要有效的六字节序列号。");

    // 供应用层核对记录中的写入内容，不能创建发送许可。
    internal static byte[] AddressWrite(ushort address, ReadOnlySpan<byte> serial)
    {
        Require(address!=0 && address!=65535,"地址无效。");
        byte hi=(byte)(address>>8),lo=(byte)address;
        if(serial.IsEmpty) return Request(0,[0,0xc0,hi,lo],null);
        CheckSerial(serial);
        return Request(0,[3,0xde,..serial,hi,lo,0,0,0,0],null);
    }

    public static byte[] Control(ushort device,ManagementCode code,byte? number=null)
    {
        Require(device!=0,"控制报文必须指定个体地址。");
        byte control=code switch
        {
            ManagementCode.连接 when number==null => 0x80,
            ManagementCode.断开 when number==null => 0x81,
            ManagementCode.确认 when number<16 => (byte)(0xc2 | number.Value<<2),
            ManagementCode.否认 when number<16 => (byte)(0xc3 | number.Value<<2),
            _=>throw new InvalidDataException("控制服务或序号错误。")
        };
        return Request(device,[control],null);
    }

    private static byte[] Request(ushort device,byte[] data,byte? sequence)
    {
        if (device==0) Require(sequence==null && data is [1,0] or [0,0xc0,..] or [3,0xdc or 0xde,..],
            "禁止用个体请求发送广播。");
        if(sequence is byte n)
        {
            Require(n<=15,"TPCI 序号越界。");
            data[0]|=(byte)(0x40 | n<<2);
        }
        return [0x11,0,0xb0,(byte)(device==0?0xe0:0x60),0,0,(byte)(device>>8),(byte)device,(byte)(data.Length-1),..data];
    }

    private static void CheckEnvelope(ReadOnlySpan<byte> cemi)
    {
        Require(cemi.Length is >=10 and <=263 && cemi[0] is 0x29 or 0x11 &&
            cemi.Length>2+cemi[1] && (cemi[2+cemi[1]]&0xd1)==0x90,
            "只接受标准普通广播或个体 L_Data.req / ind，确认帧不能作为应答。");
    }

    internal static ManagementPdu ParseReceived(Capture capture)
    {
        Require(capture.Session.Origin==Origin.Online && capture.Session.Mode==Mode.Link &&
            capture.Input.Direction==Direction.RX && capture.Input.Format!=RawFormat.TP1,
            "需要当前在线链路接收记录。");
        var cemi=capture.Input.Bytes.AsSpan(capture.LinkOffset,capture.LinkLength);
        CheckEnvelope(cemi);
        Require(cemi[0]==0x29,"需要链路指示。");
        return Parse(FrameDecoder.DecodeManagement(capture));
    }

    internal static PropertySlot? RejectedProperty(Capture capture,ushort target,ushort recipient)
    {
        if(capture.Input.Format==RawFormat.TP1) return null;
        var raw=capture.Input.Bytes.AsSpan(capture.LinkOffset,capture.LinkLength);
        if(raw.Length<10 || raw[0]!=0x29 || raw.Length<=2+raw[1] || (raw[2+raw[1]]&0xd1)!=0x90) return null;
        var f=FrameDecoder.DecodeManagement(capture);
        if(f.Status!=ParseStatus.完整 || f.Source.Value!=target || f.Destination.Value!=recipient ||
            f.AddressKind!=AddressKind.Individual ||
            f.Apdu.AsSpan() is not [3,0xd6,var obj,var pid,var hi,var lo,..]) return null;
        return new(obj,pid,(ushort)((hi&15)<<8|lo),(byte)(hi>>4));
    }

    public static ManagementPdu Parse(ReadOnlySpan<byte> cemi)
    {
        CheckEnvelope(cemi);
        var session=new Session("离线核验",Guid.Empty,Origin.Offline,Mode.Link,0,Capabilities.ForSample(Mode.Link));
        var capture=new Capture(session,0,new("",0,0,Direction.Unknown,RawFormat.cEMI,[..cemi],"","",""),
            DateTimeOffset.UnixEpoch,0,"离线",1);
        return Parse(FrameDecoder.DecodeManagement(capture));
    }

    private static ManagementPdu Parse(Frame frame)
    {
        Require(frame.Status==ParseStatus.完整 && frame.Kind is FrameKind.Request or FrameKind.Indication &&
            frame.Source.Value!=null && frame.Destination.Value!=null &&
            frame.AddressKind is AddressKind.Individual or AddressKind.Broadcast,"管理链路帧不完整或地址类型不支持。");
        var src=frame.Source.Value!.Value;
        var dst=frame.Destination.Value!.Value;
        bool broadcast=frame.AddressKind==AddressKind.Broadcast;
        Require((dst==0)==broadcast && (frame.Kind!=FrameKind.Indication || src!=0),"管理源或目的地址无效。");
        return Decode(frame.Apdu.AsSpan(),src,dst,frame.Kind);
    }

    private static ManagementPdu Decode(ReadOnlySpan<byte> a,ushort src,ushort dst,FrameKind kind)
    {
        Require(a.Length is >=1 and <=16,"TPDU 长度不支持。");
        byte? seq=(a[0]&0x40)!=0 ? (byte)((a[0]>>2)&15) : null;
        if((a[0]&0x80)!=0)
        {
            Require(a.Length==1 && dst!=0,"控制帧格式错误。");
            var control=a[0] switch
            {
                0x80=>ManagementCode.连接,0x81=>ManagementCode.断开,
                _ when (a[0]&0xc3)==0xc2=>ManagementCode.确认,
                _ when (a[0]&0xc3)==0xc3=>ManagementCode.否认,
                _=>throw new InvalidDataException("不支持的传输控制。")
            };
            return new(control,src,dst,seq,null,[],kind);
        }
        Require(a.Length>=2 && (seq!=null || a[0]<4),"非编号数据包含序号。");
        var code=(ManagementCode)(((a[0]&3)<<8)|a[1]);
        bool broadcast=code is ManagementCode.地址写 or ManagementCode.编程地址读 or ManagementCode.编程地址响应
            or ManagementCode.序列地址读 or ManagementCode.序列地址响应 or ManagementCode.序列地址写;
        Require((dst==0)==broadcast && (!broadcast || seq==null),"管理服务地址类型不匹配。");
        var body=a[2..];
        PropertySlot? property=null;
        switch(code)
        {
            case ManagementCode.描述读: case ManagementCode.编程地址读: case ManagementCode.编程地址响应:
                Require(body.Length==0,"查询或地址响应长度错误。"); break;
            case ManagementCode.描述响应: case ManagementCode.地址写:
                Require(body.Length==2,"DD0 或个体地址长度错误。"); break;
            case ManagementCode.序列地址读: case ManagementCode.序列地址响应: case ManagementCode.序列地址写:
                int expected=code==ManagementCode.序列地址读 ? 6 : code==ManagementCode.序列地址响应 ? 10 : 12;
                Require(body.Length==expected && (expected==6 || body[^2..] is [0,0]) &&
                    (expected!=12 || body[^4..] is [0,0,0,0]),"序列地址长度或保留字段不支持。");
                CheckSerial(body[..6]);
                break;
            case ManagementCode.属性读: case ManagementCode.属性响应:
                Require(body.Length>=4 && body[1]!=0,"属性头不足。");
                var slot=new PropertySlot(body[0],body[1],(ushort)((body[2]&15)<<8|body[3]),(byte)(body[2]>>4));
                property=slot;
                body=body[4..];
                Require(slot.Start+slot.Count<=4096 && (slot.Start!=0 || slot.Count<=1) &&
                    (code==ManagementCode.属性读 ? slot.Count>0 && body.IsEmpty :
                    slot.Count==0 ? body.Length<=1 : body.Length>=slot.Count && body.Length%slot.Count==0),
                    "属性元素范围、计数或长度错误。");
                break;
            default: throw new InvalidDataException("不支持该 APCI 或描述符类型。");
        }
        return new(code,src,dst,seq,property,[..body],kind);
    }
}
