using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Usb;
using static Knx.Application.DiagnosticState;

namespace M3.Tests;

internal static partial class Program
{
    private static async Task ProtocolBoundaryCases()
    {
        int count=0;
        void Pass(bool value,string label)
        {
            Check(value,label);
            Console.WriteLine($"第七轮边界 {++count} · {label}");
        }
        void Reject<T>(Action action,string label) where T:Exception
        {
            try { action(); }
            catch(T) { Pass(true,label); return; }
            throw new InvalidOperationException(label+" 未拒绝");
        }
        var clock=new ReadClock();
        var budgets=new ConnectionBudget(TimeSpan.FromMilliseconds(10),TimeSpan.FromMilliseconds(30),TimeSpan.FromMilliseconds(50));
        var link=new ManagementConnection(0x11fe,0x1101,budgets,clock);
        byte[] Ack(int n)=>Hex($"2900B060110111FE00{0xc2+4*n:X2}");
        byte[] Data(int n)=>Hex($"2900B060110111FE03{0x43+4*n:X2}400701");
        link.Open(); link.Read();
        Pass(link.Phase==ConnectionPhase.等待确认和响应,"离线连接双等待");
        clock.Ms=9;
        link.Receive(Data(0));
        Pass(link.Phase==ConnectionPhase.等待确认,"业务不替代传输确认");
        clock.Ms=10;
        Reject<TimeoutException>(()=>link.Receive(Ack(0)),"确认边界不因先到响应延长");
        Pass(!link.Active && link.Phase==ConnectionPhase.超时,"超时锁定无重发");
        Reject<InvalidOperationException>(()=>link.Read(),"终止后无隐式重启");
        link.Open();link.Read();clock.Ms+=9;link.Receive(Ack(0));
        Pass(link.Phase==ConnectionPhase.等待响应,"确认不等于设备应答");
        clock.Ms+=21;
        Reject<TimeoutException>(()=>link.Receive(Data(0)),"管理应答边界");
        link.Open(); clock.Ms+=50;
        Reject<TimeoutException>(()=>link.Read(),"空闲超时");
        link.Open(); clock.Ms--;
        Reject<TimeoutException>(()=>link.CheckTime(),"时钟倒退");
        link.Open(); link.Read();
        Reject<OperationCanceledException>(()=>link.CheckTime(new(true)),"取消连接");
        Pass(link.Phase==ConnectionPhase.已中止,"取消不可续传");
        link.Open(); link.Read();
        Reject<InvalidDataException>(()=>link.Receive(Hex("2900B060110111FE00C7")),"错序否认");
        Pass(link.Active && link.AwaitingAck,"错序未推进");
        Reject<InvalidDataException>(()=>link.Receive(Hex("2900B060110111FE00C3")),"匹配否认终止");
        link.Open();
        for(int i=0;i<34;i++)
        {
            int n=i%16;
            Check(link.Read()[9]==0x43+4*n);
            clock.Ms+=9;link.Receive(Ack(n));
            clock.Ms+=20;Check(link.Receive(Data(n)).Response?.Word==0x701);
            Check(link.Receive(Data(n)).Response==null);
        }
        Pass(link.Phase==ConnectionPhase.就绪 && link.Close()[9]==0x81 && !link.Active,"两次回绕和重复确认");
        Reject<ArgumentOutOfRangeException>(()=>new ManagementConnection(1,2,budgets with {Ack=TimeSpan.Zero},clock).Open(),"无效预算");

        const string address="2900B0E0110100000B03DDAABBCC11223312030000";
        string Extra(string more)=>$"29{more.Length/2:X2}"+more+address[4..];
        var raw=Hex(address);
        var envelope=ManagementEnvelope.Inspect(raw);
        raw[4]=0;
        Pass(envelope is {Medium:MediumEvidence.未提供,Broadcast:BroadcastEvidence.普通广播,Source:0x1101} &&
            envelope.Raw.SequenceEqual(Hex(address)),"介质未知保留原始字节");
        Pass(ManagementEnvelope.Inspect(Hex(Extra("01021203"))).Medium==MediumEvidence.PL附加信息,"PL 附加字段");
        Pass(ManagementEnvelope.Inspect(Hex(Extra("02080102030405060708"))).Medium==MediumEvidence.RF附加信息,"RF 附加字段");
        foreach(var more in new[]{"010100","02021203","0102120302080102030405060708"})
            Pass(ManagementEnvelope.Inspect(Hex(Extra(more))).Medium==MediumEvidence.无法核实,"异常或矛盾介质 "+more);
        var system=Hex(address.Replace("B0E0","A0E0"));
        Pass(ManagementEnvelope.Inspect(system).Broadcast==BroadcastEvidence.系统广播标志,"隔离系统广播标志");
        Reject<InvalidDataException>(()=>ManagementCodec.Parse(system),"系统广播不作普通目标");
        foreach(string field in new[]{"0000","1101","1102","FFFF"})
        {
            var p=ManagementCodec.Parse(Hex(address.Replace("1203",field)));
            Pass(p.Source==0x1101 && p.Hex[12..16]==field,"03DD 附加字节不替代源地址 "+field);
        }
        Reject<InvalidDataException>(()=>ManagementEnvelope.Inspect(Hex(Extra("020800"))),"截短附加字段");
        foreach(int size in new[]{1,51,52,53,54,113,114,174,175,235,236,296})
        {
            byte[] body=Enumerable.Range(0,size).Select(i=>(byte)i).ToArray();
            var reports=OfflineUsbTransfer.Split(body);
            var transfer=new OfflineUsbTransfer();
            foreach(var r in reports) transfer.Append(r);
            Pass(transfer.Complete && reports.Count==1+(Math.Max(0,size-52)+60)/61 &&
                transfer.Finish().SequenceEqual(body),"USB 边界 "+size);
        }
        // 独立向量。附加信息跨报告，重组后仍必须通过原管理解析。
        var head=Padded("01153C0008003401030000"+"292A2828"+new string('0',80)+"B060110111FE0303");
        var end=Padded("012603400701");
        var parts=new OfflineUsbTransfer();
        parts.Append(head); parts.Append(end);
        Pass(ManagementCodec.Parse(parts.Finish().AsSpan()).Word==0x701,"USB 独立两段 DD0");
        Reject<InvalidDataException>(()=>parts.Finish(),"USB 不可二次提交");
        Reject<InvalidDataException>(()=>OfflineUsbTransfer.Split([]),"空 USB 负载");
        Reject<InvalidDataException>(()=>OfflineUsbTransfer.Split(new byte[297]),"USB 超界");
        foreach(int offset in new[]{0,1,2,3,4,5,6,7,8,9,10})
        {
            var bad=head.ToArray();bad[offset]^=1;
            Reject<InvalidDataException>(()=>new OfflineUsbTransfer().Append(bad),"USB 异常首段字段 "+offset);
        }
        foreach(var sequence in new byte[][][]{[end],[head],[head,head],[head,end,end],
            [head,Padded("01360101")],[head,Padded("012400")],[head,Padded("01263E")],[head,end[..63]]})
            Reject<InvalidDataException>(()=>
            {
                var x=new OfflineUsbTransfer();
                foreach(var report in sequence) x.Append(report);
                x.Finish();
            },"USB 丢段、重复、错序或长度 "+string.Join(",",sequence.Select(s=>s[1])));
        var canceled=new OfflineUsbTransfer();
        canceled.Append(head);
        Reject<OperationCanceledException>(()=>canceled.Append(end,new(true)),"取消分片");
        Reject<InvalidDataException>(()=>canceled.Append(end),"取消不续拼");
        string[] requests=["011309000800010F01000001","011309000800010F01000005","011309000800010F01000003","01130F0008000701030000FC000801341001"];
        string[] replies=["01130B000800030F020000010004","01130A000800020F0200000503","01130A000800020F0200000301","0113100008000801030000FB00080134100100"];
        var review=new UsbCapabilityReview();
        for(int i=0;i<4;i++)
        {
            review.Accept(Padded(requests[i]),Padded(replies[i]));
            Pass(!review.ManagementAuthorized && (int)review.Stage==i+1,"链路协商不授予管理 "+i);
            var broken=new UsbCapabilityReview();
            for(int k=0;k<i;k++) broken.Accept(Padded(requests[k]),Padded(replies[k]));
            var invalid=Padded(replies[i]);
            invalid[10+invalid[6]]=9;
            Reject<InvalidDataException>(()=>broken.Accept(Padded(requests[i]),invalid),"协商能力拒绝 "+i);
            Pass(broken.Stage==UsbReviewStage.已中止,"协商失败关闭 "+i);
        }
        Reject<InvalidDataException>(()=>new UsbCapabilityReview().Accept(Padded(requests[1]),Padded(replies[1])),"协商乱序");
        Reject<OperationCanceledException>(()=>new UsbCapabilityReview().Accept(Padded(requests[0]),Padded(replies[0]),new(true)),"协商取消");
        await GatewayBoundaries(Pass);
        await EvidenceBoundaries(Pass);
        Console.WriteLine($"M12 第七轮协议与恢复专项 {count}/{count}");
    }

    private static async Task GatewayBoundaries(Action<bool,string> pass)
    {
        using var gateway=Local();
        using var data=Local();
        await using var w=StartTunnel(gateway);
        var peer=await Accept(gateway,data);
        var first=await Ready(w);
        RecordBoth(w);
        var id=SetupRead(w);
        SessionReadPlan Preview()=>w.PreviewRead(id,SessionQuery.描述符与同线范围,"1.1.1","1.1.10");
        var old=Preview();
        var pending=w.ExecuteReadAsync(Preview(),true);
        byte[] bytes=Hex("2900B0601101110A0303400701");
        async Task Inject(byte seq,byte[] value)
        {
            await data.SendAsync(Incoming(seq,value),peer);
            await Expect(data,[6,16,4,33,0,10,4,17,seq,0]);
        }
        await Inject(0,bytes); await Inject(0,bytes);
        pass(w.Rx==1 && !pending.IsCompleted && w.Protocol.Errors==0,"网关重复仅重确认");
        var altered=bytes.ToArray();altered[^1]++;
        await Inject(0,altered);
        pass((await pending).State==通信异常 && w.Rx==1 && w.Protocol.Errors==1 &&
            w.Protocol.Snapshot().Any(e=>e.Description.Contains("内容冲突")),"同序号异内容锁定异常");
        var disconnected=w.ExecuteReadAsync(Preview(),true);
        await gateway.SendAsync(Hex("061002090010110008017F0000010E57"),peer);
        await Expect(gateway,Hex("0610020A00081100"));
        pass((await disconnected).State==通信异常,"观察中断禁止重启");
        peer=await Accept(gateway,data);
        var second=await Ready(w);
        pass(first.SessionId!=second.SessionId && (await w.ExecuteReadAsync(old,true)).State==请求被拒绝,"重连旧计划失效");
        var invalid=w.ExecuteReadAsync(Preview(),true);
        await gateway.SendAsync(Incoming(0,bytes),peer);
        var wrong=Incoming(0,bytes); wrong[7]++;
        await data.SendAsync(wrong,peer);
        await data.SendAsync(Incoming(1,bytes),peer);
        await data.SendAsync(Hex("06100421000A04110000"),peer);
        await Until(()=>w.Protocol.Errors>=4);
        pass((await invalid).State==通信异常 && w.Rx==0 && w.Tx==0,"错误端点、通道、跳号与孤立 0421");
        var result=w.ExecuteReadAsync(Preview(),true);
        await Inject(0,Hex("2900B0601101110A0343400701"));
        await Inject(1,Hex("2900B0601101110A00C2"));
        pass((await result).State==状态未知 && w.Tx==0,"隧道序号、TPCI 与无连接应答分开");
        pass(w.Group.Count==0 && w.Bus.Count==3,"重连历史隔离");
    }

    private static async Task EvidenceBoundaries(Action<bool,string> pass)
    {
        const string dd="2900B060110111FE0303400701";
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var port=new BinaryPort(Transport.Usb);
            await using var w=new OnlineWorkspace(new Factory(()=>port),UsbOptions){ManagementFolder=root.FullName};
            Guid id=SetupRead(w);
            w.Connect(); await Ready(w);
            w.EnableManagementSimulation(true);
            SessionReadPlan Preview()=>w.PreviewRead(id,SessionQuery.描述符与同线范围,"1.1.2","1.1.254","",true);
            port.Respond=q=>q.Destination==0x1101?[dd]:[dd.Replace("1101","1102")];
            port.Before=()=>
            {
                if(port.Sent.Count==1) port.Stream.Deliver(Direction.RX,RawFormat.cEMI,Hex(dd[..^1]+"2"),0,13);
            };
            var conflict=await w.ExecuteReadAsync(Preview(),true);
            pass(conflict.State==请求被拒绝 && port.Sent.Count==1 && conflict.Evidence.Contains("03400702"),
                "下一次领取前到达的冲突阻止交付");
            port.Before=null;
            pass((await w.ExecuteReadAsync(Preview(),true)).State==已响应,"重新确认不继承上一事务证据");
            port.Respond=_=>["2900B060110111FE030340FFFF"];
            var unknown=await w.ExecuteReadAsync(w.PreviewRead(id,SessionQuery.设备与应用,"1.1.1","1.1.254","",true),true);
            pass(unknown.Evidence.Contains("DD0 FFFF") && unknown.Evidence.Contains("应用与版本未知"),"未知掩码不映射产品");
            var snapshot=w.Projects.Editor.Current;
            var input=new InspectionInput(new CemiManagementFormat(),InspectionTask.改址记录复核,"1.1.254","1.1.2",
                "AABBCC112233",0,7,91,0,"1100B0E0000000000D03DEAABBCC112233110200000000");
            var before=new OfflineLineImage("2900B0E0110100000B03DDAABBCC11223300000000",true,"2900B0E011010000010140");
            var after=new OfflineLineImage(before.SerialResponses.Replace("1101","1102"),true,dd.Replace("1101","1102"));
            foreach(bool remove in new[]{true,false})
            {
                string folder=Directory.CreateDirectory(Path.Combine(root.FullName,Guid.NewGuid().ToString())).FullName;
                string[] Files(string mask)=>Directory.GetFiles(folder,mask,SearchOption.AllDirectories);
                int calls=0;
                var inspector=new ManagementInspection(w.Projects.Editor,id,root.FullName,()=>
                {
                    if(Files("*.after.json").SingleOrDefault() is {} path && calls++==0)
                    {
                        if(remove) File.Delete(path);
                        else File.WriteAllText(path,"{}");
                    }
                    return true;
                });
                var r=inspector.VerifySerialWrite(folder,input,()=>before,()=>after,_=>true);
                pass(r is {State:结果不确定,Pending:true} && Files("*.verified").Length==0,"归档前回读原件丢失或损坏 "+remove);
                var block=inspector.VerifySerialWrite(folder,input,()=>throw new Exception(),()=>throw new Exception(),_=>true);
                pass(block.Pending && Files("*.pending").Length==1,"保留未决阻止再次提交 "+remove);
                var reopened=new ManagementInspection(w.Projects.Editor,id,root.FullName,()=>true);
                int write=0;
                var recovery=reopened.VerifySerialWrite(folder,input,()=>{write++;return before;},()=>after,_=>true,true);
                pass(recovery is {State:回读确认成功,Pending:false} && write==0 && Files("*.verified").Length==1,
                    "原始前置与全新回读人工恢复，零写 "+remove);
            }
            pass(ReferenceEquals(snapshot,w.Projects.Editor.Current) && w.Tx==0,"工程及实物零修改");
        }
        finally { root.Delete(true); }
    }
}
