using System.Collections.Immutable;
using Knx.Core.Contracts;

namespace Knx.Core;

public enum MediumEvidence { 未提供, PL附加信息, RF附加信息, 无法核实 }
public enum BroadcastEvidence { 个体, 普通广播, 系统广播标志 }

// 仅核对结构及附加信息。系统广播标志不授予任何管理服务，未提供介质时不推断为 TP。
public sealed record ManagementEnvelope(MediumEvidence Medium,BroadcastEvidence Broadcast,
    ushort Source,ushort Destination,ImmutableArray<byte> Raw)
{
    public static ManagementEnvelope Inspect(ReadOnlySpan<byte> cemi)
    {
        if(cemi.Length is <10 or >263 || cemi[0] is not (0x29 or 0x11))
            throw new InvalidDataException("非受支持的 cEMI 记录。");
        var session=new Session("介质核对",Guid.Empty,Origin.Offline,Mode.Link,0,Capabilities.ForSample(Mode.Link));
        var capture=new Capture(session,0,new("",0,0,Direction.Unknown,RawFormat.cEMI,[..cemi],"","",""),
            DateTimeOffset.UnixEpoch,0,"离线",1);
        return Inspect(capture);
    }

    internal static ManagementEnvelope Inspect(Capture capture)
    {
        var f=FrameDecoder.DecodeManagement(capture);
        if(f.Status!=ParseStatus.完整 || f.Kind is not (FrameKind.Indication or FrameKind.Request) ||
            f.AddressKind is not (AddressKind.Individual or AddressKind.Broadcast) ||
            f.Source.Value is not ushort source || f.Destination.Value is not ushort destination ||
            f.Kind==FrameKind.Indication && source==0)
            throw new InvalidDataException("链路不完整或地址类别不适用。");
        var raw=capture.Input.Bytes.AsSpan(capture.LinkOffset,capture.LinkLength);
        int offset=raw[1]+2;
        if((raw[offset]&0xc1)!=0x80 || (f.AddressKind==AddressKind.Broadcast)!=(destination==0))
            throw new InvalidDataException("仅核验标准帧及明确的地址类别。");
        var broadcast=destination!=0?BroadcastEvidence.个体:
            (raw[offset]&16)==0?BroadcastEvidence.系统广播标志:BroadcastEvidence.普通广播;
        var medium=MediumEvidence.未提供;
        for(int i=2;i<offset;i+=2+raw[i+1])
        {
            if(raw[i] is not (1 or 2)) continue;
            medium=medium!=MediumEvidence.未提供?MediumEvidence.无法核实:(raw[i],raw[i+1]) switch
            {
                (1,2)=>MediumEvidence.PL附加信息,
                (2,8)=>MediumEvidence.RF附加信息,
                _=>MediumEvidence.无法核实
            };
        }
        return new(medium,broadcast,source,destination,[..raw]);
    }
}
