using Knx.Core.Contracts;
using static Knx.Core.ManagementCode;

namespace Knx.Core;

// 只管理一对个体地址的编号传输。调用方串行推进。所有输出均是待核对字节，不重传业务请求。
public sealed class ManagementConnection(ushort local,ushort remote)
{
    private byte _send,_receive;
    private bool _awaiting,_responseDue;
    private PropertySlot? _expected;
    private ManagementPdu? _previous;
    public bool Active {get;private set;}
    public bool AwaitingResponse => _responseDue;
    public bool AwaitingAck => _awaiting;
    public byte[] Open()
    {
        if(Active || local==0 || remote==0 || local==remote) throw new InvalidOperationException("连接目标无效。");
        Active=true;
        _send=_receive=0;
        _previous=null;
        _awaiting=_responseDue=false;
        return ManagementCodec.Control(remote,连接);
    }

    public byte[] Read(PropertySlot? property=null)
    {
        if(!Active || _awaiting || _responseDue) throw new InvalidOperationException("连接未建立或尚未确认。");
        var bytes=property is {} slot ? ManagementCodec.Property(remote,slot,_send) : ManagementCodec.Descriptor(remote,_send);
        _expected=property;
        _responseDue=_awaiting=true;
        return bytes;
    }

    public byte[] Close()
    {
        if(!Active) throw new InvalidOperationException("连接已结束。");
        Abort();
        return ManagementCodec.Control(remote,断开);
    }

    public void Abort() { Active=false; _awaiting=_responseDue=false; _previous=null; }

    public (ManagementPdu? Response,byte[]? Control) Receive(ReadOnlySpan<byte> frame)
    {
        if(!Active) throw new InvalidOperationException("连接未建立。");
        var p=ManagementCodec.Parse(frame);
        if(p.Kind!=FrameKind.Indication || p.Source!=remote || p.Destination!=local)
            throw new InvalidDataException("连接来源或目标不符。");
        if(p.Code is 断开 or 否认)
        {
            Abort();
            throw new InvalidDataException("对端断开或否认，不重发。");
        }
        if(p.Code==确认)
        {
            if(!_awaiting || p.Sequence!=_send) throw new InvalidDataException("确认序号不符。");
            _awaiting=false;
            _send=(byte)((_send+1)&15);
            return (null,null);
        }
        if(p.Sequence is not byte n || p.Code is not (描述响应 or 属性响应))
            throw new InvalidDataException("需要编号管理应答。");
        if(n==_receive)
        {
            if(!_responseDue || (_expected is {} slot
                ? p.Code!=属性响应 || p.Property!=slot
                : p.Code!=描述响应))
            {
                Abort();
                throw new InvalidDataException("未请求的服务或属性应答。");
            }
            _responseDue=false;
            _previous=p;
            _receive=(byte)((_receive+1)&15);
            return (p,ManagementCodec.Control(remote,确认,n));
        }
        if(_previous?.Sequence==n)
        {
            if(p.Code!=_previous.Code || p.Property!=_previous.Property || p.Hex!=_previous.Hex)
            {
                Abort();
                throw new InvalidDataException("同序号应答冲突。");
            }
            return (null,ManagementCodec.Control(remote,确认,n));
        }
        return (null,ManagementCodec.Control(remote,否认,n));
    }
}
