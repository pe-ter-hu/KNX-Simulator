using Knx.Core;
using Knx.Core.Contracts;
using Knx.Tunneling;
using Knx.Usb;
using Knx.Routing;
using static Knx.Core.ManagementCode;

namespace M3.Tests;

internal static partial class Program
{
    // 常量来自公开 APCI 测试及独立构造的链路向量。期望值不由待测编码器生成。
    private static void ProtocolTests()
    {
        int count=0;
        void Pass(bool ok,string label)
        {
            Check(ok,label);
            Console.WriteLine($"管理协议通过 {++count} · {label}");
        }
        void Deny(Action f,string label)
        {
            try { f(); }
            catch(Exception e) when(e is InvalidDataException or InvalidOperationException or NotSupportedException)
            { Pass(true,label); return; }
            throw new Exception("未拒绝 "+label);
        }
        const string query="1100B06000001101010300";
        const string response="2900B060110111FE0303400701";
        const string property="1100B060000011010503D501042008";
        static string H(byte[] b)=>Convert.ToHexString(b);
        static ManagementPdu ReadPdu(string s)=>ManagementCodec.Parse(Hex(s));
        Pass(H(ManagementCodec.Descriptor(0x1101))==query,"DD0 请求");
        Pass(ReadPdu(response) is {Code:描述响应,Word:0x0701},"DD0 解析");
        Pass(H(ManagementCodec.Programming())=="1100B0E000000000010100","编程模式读");
        Pass(ReadPdu("2900B0E011010000010140") is {Code:编程地址响应,Source:0x1101},"编程模式响应");
        Pass(ReadPdu("1100B0E0000000000300C01203") is {Code:地址写,Word:0x1203},"个体地址写记录");
        Pass(H(ManagementCodec.Property(0x1101,new(1,4,8,2)))==property,"公开属性读向量");
        Pass(ReadPdu("2900B060110111FE0703D6010420081234") is {Property:{Start:8,Count:2},Hex:"1234"},"公开属性应答");
        Pass(H(ManagementCodec.SerialAddress(Hex("AABBCC112233")))=="1100B0E0000000000703DCAABBCC112233","序列号定位");
        Pass(ReadPdu("2900B0E0120300000B03DDAABBCC11223312030000") is {Code:序列地址响应,Source:0x1203},"公开序列响应");
        Pass(ReadPdu("1100B0E0000000000D03DEAABBCC112233120300000000").Code==序列地址写,"公开序列写记录");
        Pass(ReadPdu("2900B060110111FE0503D6000B0001").Property?.Count==0,"零元素拒绝响应");
        Pass(ReadPdu("2903020100B060110111FE0303400701").Word==0x701,"附加信息偏移");
        foreach(string raw in new[]{"",response[..^2],response+"FF","2E"+response[2..],
            "2900B0E0110111FE0303400701","2900B060110111FE03034D007B","2900B060110111FE0307400701",
            "2900B060110111FE010140","2900B0E011010000010300","2900B060110111FE010081",
            "2900B060110111FE0603D60104200812","2900B0E0120300000B03DDAABBCC112233120300FF"})
            Deny(()=>ReadPdu(raw),"拒绝不支持或畸形帧 "+raw);
        Deny(()=>ManagementCodec.Descriptor(0),"拒绝广播描述读");
        Deny(()=>ManagementCodec.SerialAddress(new byte[6]),"空序列");
        Deny(()=>ManagementCodec.Property(0x1101,new(0,11,4095,2)),"属性越界");
        Deny(()=>ManagementCodec.Descriptor(0x1101,16),"编号越界");
        IManagementFormat usb=new UsbAdapter.ManagementFormat(), ip=new TunnelingAdapter.ManagementFormat(),
            route=new RoutingAdapter.ManagementFormat();
        byte[] hid=Hex("0113130008000B01030000"+query+new string('0',84));
        Pass(usb.Wrap(Hex(query),0,0).SequenceEqual(hid),"USB 单报告封装");
        byte[] incoming=Hex("0113150008000D01030000"+response+new string('0',80));
        Pass(H(usb.Unwrap(incoming,0,0))==response,"USB 解包");
        foreach(int n in new[]{0,1,2,5,7,8,10})
        {
            var bad=incoming.ToArray();bad[n]^=1;
            Deny(()=>usb.Unwrap(bad,0,0),"USB 头 "+n);
        }
        Pass(H(ip.Wrap(Hex(query),7,255))=="0610042000150407FF00"+query,"隧道封装");
        var packet=Hex("06100420001704070000"+response);
        Pass(H(ip.Unwrap(packet,7,0))==response,"隧道解包");
        foreach(int n in new[]{0,1,3,5,6,7,8,9})
        {
            var bad=packet.ToArray();bad[n]^=1;
            Deny(()=>ip.Unwrap(bad,7,0),"隧道头 "+n);
        }
        Deny(()=>ip.Unwrap(Hex("06100421000A04070000"),7,0),"隧道 ACK 非设备响应");
        Pass(H(route.Unwrap(Hex("061005300013"+response),0,0))==response,"路由只读");
        Deny(()=>route.Wrap(Hex(query),0,0),"拒绝路由管理");
        Deny(()=>route.Unwrap(Hex("06100531000A04000001"),0,0),"路由丢失非设备响应");
        var c=new ManagementConnection(0x11fe,0x1101);
        Deny(()=>c.Read(),"未连接拒绝");
        Pass(H(c.Open())=="1100B060000011010080","连接");
        Pass(H(c.Read())=="1100B06000001101014300","编号请求");
        Deny(()=>c.Read(),"并发拒绝");
        Deny(()=>c.Receive(Hex("2900B060110211FE00C2")),"异源确认");
        Deny(()=>c.Receive(Hex("2900B060110111FE00C6")),"错序确认");
        Pass(c.Receive(Hex("2900B060110111FE00C2")).Response==null && !c.AwaitingAck,"传输确认不代表响应");
        Deny(()=>c.Read(),"仅确认不得启动下一请求");
        Pass(c.Receive(Hex("2900B060110111FE0347400701")).Control![9]==0xc7,"乱序否认");
        const string good="2900B060110111FE0343400701";
        var answer=c.Receive(Hex(good));
        Pass(answer.Response?.Word==0x701 && answer.Control![9]==0xc2,"编号应答");
        Pass(c.Receive(Hex(good)) is {Response:null,Control:[..,0xc2]},"重复仅确认一次业务");
        Deny(()=>c.Receive(Hex("2900B060110111FE0343400702")),"同序号冲突");
        Pass(!c.Active,"冲突后终止");
        c.Open();c.Read();
        Deny(()=>c.Receive(Hex("2900B060110111FE00C3")),"否认不自动重发");
        c.Open();c.Read();
        Deny(()=>c.Receive(Hex("2900B060110111FE0081")),"对端中断");
        c.Open();c.Read(new(0,11));
        Deny(()=>c.Receive(Hex(good)),"错误服务");
        c.Open();
        for (int i=0;i<17;i++)
        {
            int n=(i&15)<<2;
            Check(c.Read()[9]==0x43+n);
            c.Receive(Hex($"2900B060110111FE00{0xc2+n:X2}"));
            Check(c.Receive(Hex($"2900B060110111FE03{0x43+n:X2}400701")).Response?.Word==0x701);
        }
        Pass(c.Close()[9]==0x81 && !c.Active,"收发序号回绕与断开");
        var directory=Directory.CreateTempSubdirectory();
        try
        {
            var editor=new Knx.Application.ProjectSession().Editor;
            editor.Create("接口离线核对");
            Guid parent=default;
            foreach(var kind in new[]{Knx.Projects.Kind.区域,Knx.Projects.Kind.线路,Knx.Projects.Kind.设备})
            {
                var node=new Knx.Projects.Node(Guid.NewGuid(),kind,kind.ToString(),parent,1);
                editor.Apply(editor.Add(node),true);
                parent=node.Id;
            }
            editor.Save(Path.Combine(directory.FullName,"核对.knxwork"));
            var view=new Knx.Application.ManagementInspection(editor,parent,directory.FullName,()=>true);
            foreach(var (format,raw,preview) in new[]{(usb,H(incoming),H(hid)),
                (ip,H(packet),"0610042000150407FF00"+query),(route,"061005300013"+response,"仅解析路由指示")})
            {
                var result=view.Inspect(new(format,Knx.Application.InspectionTask.在线检查与同线扫描,
                    "1.1.254","1.1.1","",1,7,255,0,raw));
                Pass(result.State==Knx.Application.DiagnosticState.已响应 && result.Report.Contains("DD0 0701") &&
                    result.Report.Contains(preview),format.Name+" 经核心到工程报告");
            }
        }
        finally { directory.Delete(true); }
        Check(count==71);
        Console.WriteLine($"M12 标准报文与接口专项 {count} 组");
    }
}
