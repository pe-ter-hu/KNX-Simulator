using System.Collections.Immutable;

namespace Knx.Usb;

// 仅处理离线报告，不创建设备句柄。首段长度采用公开实现的本段长度约定，不能推论端点权限。
public sealed class OfflineUsbTransfer
{
    private readonly List<byte> _body=[];
    private int _next=1;
    private bool _closed;
    public int Received=>_next-1;
    public bool Complete { get;private set; }

    public static IReadOnlyList<byte[]> Split(ReadOnlySpan<byte> body)
    {
        if(body.Length is 0 or >296) throw new InvalidDataException("离线 USB 负载限 1～296 字节。");
        bool partial=body.Length>52;
        var packets=new List<byte[]>();
        while(!body.IsEmpty)
        {
            bool start=packets.Count==0;
            int take=Math.Min(start?52:61,body.Length);
            int flags=(start?1:0)|(partial?4:0)|(take==body.Length?2:0);
            var packet=new byte[64];
            packet[0]=1;
            packet[1]=(byte)(((packets.Count+1)<<4)|flags);
            packet[2]=(byte)(take+(start?8:0));
            if(start)
            {
                packet[4]=8; packet[6]=(byte)take;
                packet[7]=1; packet[8]=3;
            }
            body[..take].CopyTo(packet.AsSpan(start?11:3));
            body=body[take..];
            packets.Add(packet);
        }
        return packets.AsReadOnly();
    }

    // 每组记录须有显式边界。即使已看到结束标记，也要调用 Finish 才能提交完整结果。
    public void Append(ReadOnlySpan<byte> packet,CancellationToken token=default)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if(_closed || Complete || _next>5 || packet.Length!=64 || packet[0]!=1 || packet[1]>>4!=_next)
                throw new InvalidDataException("报告长度、状态或序号错误。");
            bool start=_next==1;
            int flags=packet[1]&15;
            int count=packet[2]-(start?8:0);
            if(start)
            {
                if(flags is not (3 or 5) || count is <1 or >53 || flags==5 && count!=52 ||
                    packet[3]!=0 || packet[4]!=8 || packet[5]!=0 || packet[6]!=count ||
                    packet[7]!=1 || packet[8]!=3 || packet[9]!=0 || packet[10]!=0)
                    throw new InvalidDataException("首段、协议或 cEMI 长度不符。");
            }
            else if(flags is not (4 or 6) || count is <1 or >61 || flags==4 && (count!=61 || _next==5))
                throw new InvalidDataException("续段长度或结束标记错误。");
            _body.AddRange(packet.Slice(start?11:3,count));
            _next++;
            Complete=(flags&2)!=0;
        }
        catch { Cancel(); throw; }
    }

    public ImmutableArray<byte> Finish(CancellationToken token=default)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if(_closed || !Complete) throw new InvalidDataException("缺段或已结束，拒绝部分结果。");
            return [.._body];
        }
        finally { Cancel(); }
    }

    public void Cancel() { _closed=true; Complete=false; _body.Clear(); }
}

public enum UsbReviewStage { 支持格式, 已激活格式, 总线状态, 通信模式, 链路已核对, 已中止 }

// 严格按 M3 既有四对握手回放，不向接口查询、写入或自动变更通信模式。
public sealed class UsbCapabilityReview
{
    public UsbReviewStage Stage { get;private set; }
    public bool ManagementAuthorized=>false;
    public void Accept(ReadOnlySpan<byte> query,ReadOnlySpan<byte> reply,CancellationToken token=default)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if(Stage>=UsbReviewStage.链路已核对 || !Valid(query) || !Valid(reply))
                throw new InvalidDataException("协商阶段或单报告头不符。");
            var input=query.Slice(11,query[6]);
            var output=reply.Slice(11,reply[6]);
            if(Stage==UsbReviewStage.通信模式)
            {
                if(query[7]!=1 || reply[7]!=1 || query[8]!=3 || reply[8]!=3 ||
                    input is not [0xfc,0,8,1,0x34,0x10,1] || output is not [0xfb,0,8,1,0x34,0x10,1,0])
                    throw new InvalidDataException("链路模式未核实。");
            }
            else
            {
                if(query[7]!=15 || query[8]!=1 || reply[7]!=15 || reply[8]!=2 ||
                    input.Length!=1 || output.IsEmpty || input[0]!=output[0])
                    throw new InvalidDataException("协商请求和响应不匹配。");
                bool ok=Stage switch
                {
                    UsbReviewStage.支持格式=>output is [1,_,var mask] && (mask&4)!=0,
                    UsbReviewStage.已激活格式=>output is [5,3],
                    UsbReviewStage.总线状态=>output is [3,1],
                    _=>false
                };
                if(!ok) throw new InvalidDataException("能力不足或步骤次序不符。");
            }
            Stage++;
        }
        catch { Stage=UsbReviewStage.已中止; throw; }
    }

    private static bool Valid(ReadOnlySpan<byte> r)=>r.Length==64 && r[0]==1 && r[1]==0x13 &&
        r[2]==8+r[6] && r[3]==0 && r[4]==8 && r[5]==0 && r[6] is >=1 and <=53 && r[9]==0 && r[10]==0;
}
