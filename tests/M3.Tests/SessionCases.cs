using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Projects;
using Knx.Tunneling;
using Knx.Usb;
using Knx.ViewModels;
using static Knx.Application.DiagnosticState;
using static Knx.Application.SessionQuery;

namespace M3.Tests;

internal static partial class Program
{
    private sealed class ReadClock:TimeProvider
    {
        public long Ms;
        public override long TimestampFrequency=>1000;
        public override long GetTimestamp()=>Ms;
    }

    // 只用二进制 cEMI 和既有单一接收路径。不使用模拟管理答复或批次结束标志。
    private sealed class BinaryPort(Transport kind):IManagementReadLoop
    {
        public ManagementProfile Profile {get;set;}=new(ManagementSource.协议回环,"本机字节",0x11fe,1,"",
            [..Enum.GetValues<ManagementService>().Where(s=>s!=ManagementService.地址写入)
                .Select(s=>new ManagementAbility(s,Support.Yes,"离线向量"))]);
        public LinkStream Stream=null!;
        public List<string> Sent=[];
        public Func<ManagementPdu,string[]> Respond=_=>[];
        public Action? Before;
        public TaskCompletionSource Stop=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<LinkProfile> OpenAsync(ProtocolLog log,CancellationToken token)=>
            Task.FromResult(new LinkProfile(Profile.Interface,Capabilities.ForSample(Mode.Link) with {Management=Profile},"无驱动"));
        public Task RunAsync(LinkStream stream,CancellationToken token)
        {
            Stream=stream;
            return Stop.Task.WaitAsync(token);
        }
        public Task<SendResult> SendAsync(AuthorizedFrame permit,CancellationToken token)=>
            throw new InvalidOperationException("协议回环严禁使用链路发送入口。");
        public Task EvaluateReadOnlyAsync(AuthorizedFrame permit,CancellationToken token)
        {
            Before?.Invoke();
            try { permit.Claim(Stream); throw new Exception("不能领取为群组"); } catch(InvalidOperationException){}
            try { permit.ClaimFixture(Stream); throw new Exception("不能领取为模拟"); } catch(InvalidOperationException){}
            var bytes=permit.ClaimReadSample(Stream);
            try { permit.ClaimReadSample(Stream); throw new Exception("不允许二次领取"); } catch(InvalidOperationException){}
            IManagementFormat format=kind==Transport.Usb?new UsbAdapter.ManagementFormat():new TunnelingAdapter.ManagementFormat();
            byte seq=(byte)Sent.Count;
            var request=format.Unwrap(format.Wrap(bytes.AsSpan(),17,seq),17,seq);
            var q=ManagementCodec.Parse(request);
            Check(q.Code is ManagementCode.描述读 or ManagementCode.编程地址读 or ManagementCode.属性读 or ManagementCode.序列地址读);
            Sent.Add(Convert.ToHexString(request));
            foreach(var raw in Respond(q))
            {
                byte[] link=Hex(raw);
                if(kind==Transport.Usb)
                    Stream.Deliver(Direction.RX,RawFormat.UsbHid,
                        Padded($"0113{link.Length+8:X2}0008{link.Length:X4}01030000"+raw),11,link.Length);
                else Stream.Deliver(Direction.RX,RawFormat.KnxNetIp,Incoming((byte)Stream.Rx,link),10,link.Length);
            }
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }

    private static Guid SetupRead(OnlineWorkspace w)
    {
        var editor=w.Projects.Editor;
        editor.Create("本机观察");
        Guid id=default;
        foreach(var kind in new[]{Kind.区域,Kind.线路,Kind.设备})
        {
            var n=new Node(Guid.NewGuid(),kind,kind.ToString(),id,1);
            editor.Apply(editor.Add(n),true);
            id=n.Id;
        }
        return id;
    }

    private static async Task SessionCases()
    {
        int count=0;
        void Pass(bool ok,string label)
        {
            Check(ok,label);
            Console.WriteLine($"会话专项 {++count} · {label}");
        }
        void Deny(Action f,string label)
        {
            try { f(); }
            catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException)
            { Pass(true,label); return; }
            throw new Exception("未拒绝 "+label);
        }
        const string dd="2900B060110111FE0303400701",program="2900B0E011010000010140",
            sn="AABBCC112233",locate="2900B0E0110100000B03DDAABBCC11223312030000",
            size="2900B060110111FE0703D6004710000003",page="2900B060110111FE0B03D600473001000000010003",
            type="2900B060110111FE0703D6020110010003",app="2900B060110111FE0A03D6020D1001AABB000114",
            first="1.1.1",second="1.1.2",local="1.1.254";
        static string Other(string s)=>s.Replace("1101","1102");
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var port=new BinaryPort(Transport.Tunneling);
            var clock=new ReadClock();
            await using var w=new OnlineWorkspace(new Factory(()=>port),new(Transport.Tunneling,"本机"),maxRetries:0)
                {ManagementTime=clock,ManagementFolder=root.FullName};
            Guid id=SetupRead(w);
            var snapshot=w.Projects.Editor.Current;
            var inspector=new ManagementInspection(w.Projects.Editor,id,root.FullName,()=>true);
            InspectionResult Info(string text,byte index=0)=>inspector.Inspect(new(new CemiManagementFormat(),
                InspectionTask.设备信息,local,first,"",index,0,0,0,text));
            string full=string.Join('\n',size,page,type,app);
            Pass(Info("").Report.Contains("03D500471000"),"自动发现计数请求");
            Pass(Info(full).Report.Contains("版本 20（1.4）"),"对象表发现索引 2");
            Pass(Info(page+"\n"+full).State==已响应,"乱序、同值重叠");
            Pass(Info(full.Replace(page,"2900B060110111FE0703D6004710030003\n2900B060110111FE0903D60047200100000001")).State==已响应,"逆序分页");
            Pass(Info(full.Replace(size,size[..^1]+"4")).State==请求被拒绝,"缺页");
            Pass(Info(full.Replace(size,size[..^2]+"41")).State==请求被拒绝,"计数超过 64");
            Pass(Info(full.Replace(size,size[..^1]+"2")).State==请求被拒绝,"页超界");
            Pass(Info(full+"\n"+size[..^1]+"4").State==请求被拒绝,"重复计数冲突");
            Pass(Info(full+"\n"+page[..^1]+"4").State==请求被拒绝,"重叠类型冲突");
            Pass(Info(full.Replace(size+"\n","")).State==请求被拒绝,"无计数");
            Pass(Info(full.Replace("30010000","30010001")).State==请求被拒绝,"对象零异常");
            Pass(Info(full.Replace(type+"\n","")).State==请求被拒绝,"表不能替代 PID 1");
            Pass(Info(size+"\n"+page.Replace("00010003","00030003")).Report.Contains("无唯一"),"多应用不自动选择");
            Pass(Info(full.Replace("00010003","00030003"),2).State==已响应,"多应用手工选择");
            Pass(Info(full,1).State==请求被拒绝,"手工索引与目录冲突");
            Pass(Info(full.Replace("00010003","00010004")).State==请求被拒绝,"非应用对象");
            Pass(Info(dd).Report.Contains("应用与版本未知"),"无表、无版本");
            string connected=string.Join('\n',new[]{
                ">1100B060000011010080",
                ">1100B060000011010543D500471000","2900B060110111FE00C2",size.Replace("03D6","43D6"),">1100B0600000110100C2",
                ">1100B060000011010547D500473001","2900B060110111FE00C6",page.Replace("03D6","47D6"),">1100B0600000110100C6",
                ">1100B06000001101054BD502011001","2900B060110111FE00CA",type.Replace("03D6","4BD6"),">1100B0600000110100CA",
                ">1100B06000001101054FD5020D1001","2900B060110111FE00CE",app.Replace("03D6","4FD6"),">1100B0600000110100CE",
                ">1100B060000011010081"});
            InspectionResult Connected(string data)=>inspector.Inspect(new(new CemiManagementFormat(),
                InspectionTask.编号连接设备信息,local,first,"",0,0,0,0,data));
            Pass(Connected(connected).Report.Contains("版本 20（1.4）"),"编号管理连接下自动发现与版本");
            Pass(Connected(connected.Replace("47D500473001","47D500472001")).State==请求被拒绝,"编号连接分页请求不匹配");
            w.Connect(); await Ready(w); await Until(()=>port.Stream!=null);
            RecordBoth(w);
            SessionReadPlan Plan(SessionQuery q=描述符与同线范围,string end=first,string serial="")=>
                w.PreviewRead(id,q,end,local,serial,true);
            Task<ManagementResult> Run(SessionQuery q=描述符与同线范围,string end=first,string serial="")=>
                w.ExecuteReadAsync(Plan(q,end,serial),true);
            Deny(()=>Plan(),"默认拒绝回环");
            w.EnableManagementSimulation(true);
            Deny(()=>w.PreviewRead(id,描述符与同线范围,first,local),"回环不可冒充被动会话");
            Deny(()=>Plan(描述符与同线范围,"1.2.2"),"越线");
            Deny(()=>w.PreviewRead(id,描述符与同线范围,first,"1.1.9","",true),"接收地址非当前接口");
            Deny(()=>Plan(改址前核对,second),"缺序列");
            Deny(()=>Plan(改址后核对,first,sn),"同址");
            Deny(()=>Plan(设备与应用,second),"单址越界");
            Deny(()=>Plan(序列号定位,first,"000000000000"),"空序列");
            var denied=Plan();
            Pass((await w.ExecuteReadAsync(denied,false)).State==未执行,"未确认");
            Pass((await w.ExecuteReadAsync(denied,true)).State==请求被拒绝,"预览不可复用");
            var expired=Plan();
            clock.Ms=60000;
            Pass((await w.ExecuteReadAsync(expired,true)).State==请求被拒绝,"确认边界");
            port.Before=()=>clock.Ms+=60000;
            Pass((await Run()).State==请求被拒绝 && port.Sent.Count==0,"最终领取过期，零提交");
            port.Before=null;
            port.Respond=q=>q.Destination==0x1101?[dd,dd]:[Other(dd)];
            var scan=await Run(描述符与同线范围,second);
            Pass(scan.State==已响应 && scan.Evidence.Contains("2/2") &&
                port.Sent.SequenceEqual(["1100B06000001101010300","1100B06000001102010300"]),"串行扫描与同值重复");
            Pass(w.Bus.Count==3 && w.Group.Count==0 && w.Tx==0,"独立监视，未伪造 TX");
            port.Respond=_=>[Other(dd),dd.Replace("11FE","11FD"),program,dd.Replace("0340","4340"),"2E"+dd[2..]];
            Pass((await Run()).State==通信超时,"错目标、错服务、编号、确认不能推进");
            port.Respond=_=>[dd,dd[..^1]+"2"];
            Pass((await Run()).State==请求被拒绝,"DD0 冲突");
            port.Respond=_=>[program];
            Pass((await Run(编程候选)).State==已响应,"编程候选");
            port.Respond=_=>[program,program];
            Pass((await Run(编程候选)).State==请求被拒绝,"同址编程证据不唯一");
            port.Respond=_=>[Other(program),program];
            Pass((await Run(编程候选)).State==请求被拒绝,"不同编程候选");
            port.Respond=_=>[locate];
            Pass((await Run(序列号定位,first,sn)).State==已响应,"序列按源地址核对");
            Pass((await Run(序列号定位,first,"AABBCC112234")).State==请求被拒绝,"错序列");
            port.Respond=_=>[locate,Other(locate)];
            Pass((await Run(序列号定位,first,sn)).State==请求被拒绝,"相同序列不同地址");
            port.Respond=q=>q.Code switch
            {
                ManagementCode.描述读=>[dd],
                ManagementCode.编程地址读=>[program],
                _=>[locate]
            };
            Pass((await Run(改址前核对,second,sn)).State==状态未知,"新址静默不放行");
            port.Respond=q=>[q.Destination==0x1102?Other(dd):dd];
            Pass((await Run(改址前核对,second,sn)).State==请求被拒绝,"新址占用");
            Pass((await Run(改址后核对,second,sn)).State==请求被拒绝,"旧址仍响应");
            port.Respond=q=>[q.Code==ManagementCode.描述读?Other(dd):Other(locate)];
            Pass((await Run(改址后核对,second,sn)).State==状态未知,"回读命中仍不可结案");
            port.Respond=q=>q.Property switch
            {
                null=>[dd], {Pid:11}=>["2900B060110111FE0B03D6000B1001"+sn],
                {Pid:12}=>["2900B060110111FE0703D6000C1001AABB"],
                {Pid:71,Start:0}=>[size], {Pid:71}=>[page], {Pid:1}=>[type],{Pid:13}=>[app],_=>[]
            };
            var details=await Run(设备与应用,first,sn);
            Pass(details.State==已响应 && details.Evidence.Contains("版本 20（1.4）") &&
                details.Evidence.Contains("厂家代码 AABB"),"串行属性和对象发现");
            port.Respond=q=>q.Property is {Pid:11}?["2900B060110111FE0503D6000B0001"]:[];
            Pass((await Run(设备与应用)).State==请求被拒绝,"拒绝零元素");
            using var cancel=new CancellationTokenSource();
            var pending=w.ExecuteReadAsync(Plan(),true,cancel.Token);
            Pass((await Run()).State==请求被拒绝,"跨步骤互斥");
            cancel.Cancel();
            Pass((await pending).State==用户取消,"取消无重试");
            var invalid=Plan();
            w.EnableManagementSimulation(false);
            Pass((await w.ExecuteReadAsync(invalid,true)).State==请求被拒绝,"停用后旧预览无效");
            w.EnableManagementSimulation(true);
            var original=port.Profile;
            var changed=Plan();
            port.Profile=original with {Revision=2};
            Pass((await w.ExecuteReadAsync(changed,true)).State==请求被拒绝,"能力替换");
            port.Profile=original;
            port.Respond=_=>[];
            port.Before=()=>port.Stream.Protocol.Note(Arrival.Now(),Direction.RX,"丢失",[],true);
            Pass((await Run()).State==通信异常,"输入异常拒绝领取");
            port.Before=null;
            Pass(ReferenceEquals(snapshot,w.Projects.Editor.Current) && w.Tx==0,"工程快照不变且无物理发送");
            port.Respond=_=>[dd];
            port.Before=()=>port.Stream.Deliver(Direction.RX,RawFormat.cEMI,Hex(dd[..^1]+"2"),0,13);
            Pass((await Run()).State==已响应,"领取前已入队的冲突记录不属于新请求");
            port.Before=null;
            port.Respond=_=>
            {
                port.Stream.Deliver(new Arrival(DateTimeOffset.Now,1),Direction.RX,RawFormat.cEMI,Hex(dd),0,13);
                port.Stream.Deliver(new Arrival(DateTimeOffset.Now,System.Diagnostics.Stopwatch.GetTimestamp()+
                    2*System.Diagnostics.Stopwatch.Frequency),Direction.RX,RawFormat.cEMI,Hex(dd),0,13);
                return [];
            };
            Pass((await Run()).State==通信超时,"旧时刻与超窗应答均无效");
            port.Respond=_=>Enumerable.Repeat(dd,513).ToArray();
            Pass((await Run()).State==通信异常,"窗口溢出拒绝部分成功");
            port.Respond=q=>q.Property switch
            {
                {Pid:71,Start:0}=>[size], {Pid:71}=>[page.Replace("00010003","00030003")],_=>[]
            };
            int before=port.Sent.Count;
            var multi=await Run(设备与应用);
            Pass(multi.State==已响应 && multi.Evidence.Contains("无唯一") && port.Sent.Count==before+7,
                "多应用不发后续类型与版本读");
            port.Respond=q=>q.Property switch
            {
                {Pid:71,Start:0}=>[size], {Pid:71}=>[page],{Pid:1}=>[type[..^1]+"4"],_=>[]
            };
            before=port.Sent.Count;
            Pass((await Run(设备与应用)).State==请求被拒绝 && port.Sent.Count==before+8,"错误类型阻断版本请求");
            port.Respond=_=>[locate[..^8]+"22330000",locate];
            Pass((await Run(序列号定位,first,sn)).State==请求被拒绝,"03DD 附加值不同拒绝合并");
            port.Respond=_=>["2900B060110211FE0081"];
            Pass((await Run(改址前核对,second,sn)).State==请求被拒绝,"拟用地址断开也属占用反证");
            port.Respond=_=>["2900B060110111FE00C3"];
            Pass((await Run(改址后核对,second,sn)).State==请求被拒绝,"原地址否认不能作空闲依据");
            var stale=Plan();
            w.Projects.Editor.Create("更换工程",true);
            Pass((await w.ExecuteReadAsync(stale,true)).State==请求被拒绝,"工程切换");
            var usbLoop=new BinaryPort(Transport.Usb){Respond=_=>[dd]};
            await using(var test=new OnlineWorkspace(new Factory(()=>usbLoop),UsbOptions){ManagementFolder=root.FullName})
            {
                var target=SetupRead(test);
                test.Connect(); await Ready(test);
                test.EnableManagementSimulation(true);
                SessionReadPlan UsbPlan()=>test.PreviewRead(target,描述符与同线范围,first,local,"",true);
                Pass((await test.ExecuteReadAsync(UsbPlan(),true)).State==已响应,"USB 单报告纯字节回环");
                var interrupted=test.ExecuteReadAsync(UsbPlan(),true);
                usbLoop.Stop.SetException(new IOException("中断"));
                Pass((await interrupted).State==通信异常 && usbLoop.Sent.Count==2,"中断不重发");
            }

            foreach(var kind in new[]{Transport.Usb,Transport.Routing})
            {
                var partial=new BinaryPort(kind);
                if(kind==Transport.Usb) partial.Profile=partial.Profile with
                    {Services=[..partial.Profile.Services.Where(a=>a.Service!=ManagementService.属性读取)]};
                await using var gated=new OnlineWorkspace(new Factory(()=>partial),new(kind,"本机")){ManagementFolder=root.FullName};
                var target=SetupRead(gated);
                gated.Connect(); await Ready(gated);
                gated.EnableManagementSimulation(true);
                Deny(()=>gated.PreviewRead(target,设备与应用,first,local,"",true),
                    kind==Transport.Usb?"缺少逐项属性能力":"路由即便声明回环能力也拒绝主动查询");
            }
            var hid=new Hid();
            await using(var usb=new OnlineWorkspace(new Factory(()=>new UsbAdapter(hid)),UsbOptions){ManagementFolder=root.FullName})
            {
                var target=SetupRead(usb);
                usb.Connect(); await Ready(usb);
                usb.EnableManagementSimulation(true);
                Deny(()=>usb.PreviewRead(target,描述符与同线范围,first,local,"",true),"真实 USB 适配器无主动许可");
                var vm=new SessionObservationViewModel(usb,target,()=>true){Local=local,Confirm=_=>true};
                hid.Receive(Padded("0113150008000D01030000"+dd[..^1]+"2"));
                await Until(()=>usb.Rx==1);
                vm.Observe.Execute(null);
                hid.Receive(Padded("0113150008000D01030000"+dd));
                await vm.Pending;
                Pass(vm.Status=="已响应" && vm.Report.Contains("DD0 0701") && !vm.Report.Contains("0702"),"USB 实际接收路径与旧记录隔离");
                Pass(hid.Writes.Count==4 && usb.Tx==0,"仅既有四次握手");
                string path=Path.Combine(root.FullName,"证据.txt");
                vm.Pick=()=>path;
                vm.Export.Execute(null);
                Pass(File.ReadAllText(path)==vm.Report,"报告原始证据");
                File.WriteAllText(path,"原始内容");
                vm.Export.Execute(null);
                Pass(File.ReadAllText(path)=="原始内容" && vm.Status.Contains("失败"),"导出禁止覆盖");
                vm.End=second;
                Pass(vm.Report=="" && !vm.Export.CanExecute(null),"范围变化撤销旧报告入口");
            }

            using var control=Local();
            using var data=Local();
            await using var tunnel=StartTunnel(control);
            var client=await Accept(control,data);
            await Ready(tunnel);
            var device=SetupRead(tunnel);
            tunnel.EnableManagementSimulation(true);
            Deny(()=>tunnel.PreviewRead(device,描述符与同线范围,first,local),"拒绝与 CRD 不一致的地址");
            Deny(()=>tunnel.PreviewRead(device,描述符与同线范围,first,"1.1.10","",true),"隧道拒绝主动管理");
            RecordBoth(tunnel);
            var passive=tunnel.ExecuteReadAsync(tunnel.PreviewRead(device,描述符与同线范围,first,"1.1.10"),true);
            await data.SendAsync(Incoming(0,Hex(dd.Replace("11FE","110A"))),client);
            await Expect(data,Hex("06100421000A04110000"));
            Pass(!passive.IsCompleted,"协议确认不等待观察窗口");
            var result=await passive;
            Pass(result.State==已响应 && result.Evidence.Contains("DD0 0701"),"隧道数据端点、通道及接收地址");
            Pass(tunnel.Tx==0 && tunnel.Group.Count==0 && tunnel.Bus.Count==1 && data.Available==0,"仅协议 ACK，无业务发送");
            Console.WriteLine($"M12 会话读取与对象表专项 {count}/{count}，未接实物。");
        }
        finally { root.Delete(true); }
    }
}
