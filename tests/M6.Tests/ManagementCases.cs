using System.Collections.Immutable;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Projects;
using static Knx.Application.DiagnosticState;
using static Knx.Core.Contracts.ManagementService;

internal static partial class Program
{
    private sealed class FixturePort : ILinkProvider,IManagementFixture
    {
        public ManagementProfile Profile {get;set;} = new(ManagementSource.事务模拟,"M12",0x11fe,1,"SIM-01",
            Enum.GetValues<ManagementService>().Select(x=>new ManagementAbility(x,Support.Yes,"本机合成证据")).ToImmutableArray());
        public bool TargetUnchanged=true;
        public bool StillUnique(string identity,ushort original,ushort destination) =>
            TargetUnchanged && identity=="SIM-01" && original==0x1101 && destination==0x1102;
        public List<ManagementRequest> Requests {get;} = [];
        public LinkStream Stream = null!;
        public Action<int>? Before;
        public Action<ManagementRequest>? Claimed;
        public Func<ManagementReply,ManagementReply?> Filter = r=>r;
        public AuthorizedFrame? Last;
        public readonly TaskCompletionSource Disconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<PortChoice> List(Transport kind)=>[];
        public ILinkAdapter Create(LinkOptions options)=>this;
        public Task<LinkProfile> OpenAsync(ProtocolLog log,CancellationToken token) =>
            Task.FromResult(new LinkProfile("M12",Capabilities.ForSample(Mode.Link) with
            { Management=Profile, GroupRead=Support.Yes, GroupWrite=Support.Yes },"本机替身"));
        public Task RunAsync(LinkStream stream,CancellationToken token)
        {
            Stream=stream;
            return Disconnect.Task.WaitAsync(token);
        }
        public Task<SendResult> SendAsync(AuthorizedFrame frame,CancellationToken token)
        {
            Last=frame;
            Before?.Invoke(Requests.Count+1);
            var q=frame.ClaimFixture(Stream);
            Requests.Add(q);
            Claimed?.Invoke(q);
            bool free=q.Service==地址占用;
            var reply=new ManagementReply(q,q.Address,Profile.LocalAddress,free?"":q.Identity,
                free?0:1,true,q.Service==编程识别,free);
            if(Filter(reply) is {} answer)
            {
                Stream.DeliverFixture(answer);
                Stream.EndFixtureBatch(q);
            }
            return Task.FromResult(new SendResult(true,"仅模拟接口确认",true));
        }
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }

    private static async Task ManagementCases()
    {
        int passed=0;
        void Pass(string detail)=>Console.WriteLine($"A 通过 {++passed} · {detail}");
        static void Reject(Action action)
        {
            try { action(); }
            catch(InvalidOperationException) { return; }
            throw new Exception("没有拒绝不安全请求");
        }
        string project=FilePath("事务.knxwork");
        var source=Manual(project);
        Guid id=source.Current!.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        source.Close();
        string Home()=>FilePath("事务-"+Guid.NewGuid().ToString("N"));
        async Task<OnlineWorkspace> Start(FixturePort port,string? folder=null,TimeProvider? time=null,int capacity=64)
        {
            var w=new OnlineWorkspace(port,new(Transport.Usb,"模拟"),capacity,maxRetries:0)
                { ManagementFolder=folder??Home(), ManagementTime=time??TimeProvider.System };
            w.Projects.Editor.Open(project);
            w.Connect();
            await WaitForRecording(w);
            w.EnableManagementSimulation(true);
            return w;
        }
        ManagementPlan Plan(OnlineWorkspace w,ManagementAction action=ManagementAction.模拟改址)=>
            w.PreviewManagement(id,"SIM-01",action,action==ManagementAction.核对目标?"1.1.1":"1.1.2");
        static int Writes(FixturePort p)=>p.Requests.Count(q=>q.Service==地址写入);
        {
            var p=new FixturePort();
            await using var w=await Start(p);
            var t=Plan(w);
            Check((await w.ExecuteManagementAsync(t,false)).State==未执行);
            Check((await w.ExecuteManagementAsync(t,true)).State==请求被拒绝 && p.Requests.Count==0);
            Pass("确认取消即作废");
            Reject(()=>w.PreviewManagement(id,"SIM-02",ManagementAction.模拟改址,"1.1.2"));
            Reject(()=>w.PreviewManagement(id,"SIM-01",ManagementAction.模拟改址,"1.2.2"));
            Reject(()=>w.PreviewManagement(id,"SIM-01",ManagementAction.核对目标,"1.1.2"));
            Pass("目标、服务与范围");
            var pending=Plan(w);
            w.EnableManagementSimulation(false);
            Reject(()=>Plan(w));
            w.EnableManagementSimulation(true);
            Check((await w.ExecuteManagementAsync(pending,true)).State==请求被拒绝 && p.Requests.Count==0);
            Pass("停用再开不恢复旧许可");
            var another=new FixturePort();
            await using var other=await Start(another);
            Check((await other.ExecuteManagementAsync(Plan(w),true)).State==请求被拒绝 && another.Requests.Count==0);
            Pass("跨工作区拒绝");
            w.Record(MonitorKind.Bus,true);
            w.Record(MonitorKind.Group,true);
            var raw=Convert.FromHexString("2900BCE011010A03010081");
            p.Stream.Deliver(Direction.RX,RawFormat.cEMI,raw,0,raw.Length);
            w.Change(w.Bus,()=>{});
            var bus=w.Bus.Visible().Single();
            var group=w.Group.Visible().Single();
            var plan=Plan(w);
            var sibling=Plan(w);
            var result=await w.ExecuteManagementAsync(plan,true);
            Check(result.State==回读确认成功 && !result.Pending,result.Evidence);
            Check(p.Requests.Select(r=>r.Service).SequenceEqual([地址占用,编程识别,地址写入,身份回读,地址占用]));
            Check(p.Requests.All(q=>q.Operation==plan.Operation && q.Device==id && q.Session==w.Current!.SessionId) &&
                Writes(p)==1 && !w.Projects.Editor.Dirty && w.Projects.Editor.Current!.Get(id).Number==1);
            Pass("一次交付、身份回读、新旧地址核对、无工程变更");
            Reject(()=>p.Last!.ClaimFixture(p.Stream));
            Reject(()=>p.Last!.Claim(p.Stream));
            Check((await w.ExecuteManagementAsync(plan,true)).State==请求被拒绝 && Writes(p)==1);
            Pass("禁止重复领取、转成字节或重复提交");
            Check((await w.ExecuteManagementAsync(sibling,true)).State==请求被拒绝 && Writes(p)==1);
            Pass("交付后同代旧预览失效");
            Check(w.Tx==0 && w.Rx==1 && w.Parsed==1 && ReferenceEquals(bus,w.Bus.Visible().Single()) &&
                ReferenceEquals(group,w.Group.Visible().Single()));
            Pass("统一入队与双监视器历史隔离");
        }
        foreach (var kind in new[]{"未核实","实物","缺服务","证据空","自身地址","能力重复"})
        {
            var p=new FixturePort();
            var profile=p.Profile;
            p.Profile=kind switch
            {
                "未核实"=>profile with {Source=ManagementSource.未核实},
                "实物"=>profile with {Source=ManagementSource.实物},
                "缺服务"=>profile with {Services=[..profile.Services.Where(x=>x.Service!=身份回读)]},
                "证据空"=>profile with {Services=[..profile.Services.Select(x=>x with {Evidence=""})]},
                "自身地址"=>profile with {LocalAddress=0x1102},
                _=>profile with {Services=profile.Services.Add(profile.Services.Single(x=>x.Service==地址写入))}
            };
            await using var w=await Start(p);
            Reject(()=>Plan(w));
            Check(p.Requests.Count==0);
            Pass(kind+" 禁发");
        }
        foreach(var fault in new[]{"能力变化","工程重开","最终过期","撤销授权","取消","产品变化","落盘失败","目标变化"})
        {
            var time=new LabTime();
            var p=new FixturePort();
            string root=Home();
            await using var w=await Start(p,root,time);
            using var cancel=new CancellationTokenSource();
            var plan=Plan(w);
            if(fault=="落盘失败") File.WriteAllText(root,"保留");
            p.Before=n=>
            {
                if(n!=3) return;
                switch(fault)
                {
                    case "目标变化": p.TargetUnchanged=false; break;
                    case "能力变化": p.Profile=p.Profile with {Revision=2}; break;
                    case "工程重开": w.Projects.Editor.Open(project); break;
                    case "最终过期": time.Now=60100; break;
                    case "撤销授权": w.EnableManagementSimulation(false); break;
                    case "取消": cancel.Cancel(); break;
                    case "产品变化":
                        string folder=Directory.CreateDirectory(Path.Combine(root,"Products")).FullName;
                        File.WriteAllText(Path.Combine(folder,"products.json"),"非有效版本");
                        break;
                }
            };
            time.Now=59999;
            var result=await w.ExecuteManagementAsync(plan,true,cancel.Token);
            Check(result.State is 请求被拒绝 or 用户取消 or 通信异常 && Writes(p)==0 && !result.Pending,result.Evidence);
            if(fault=="最终过期") Check(Directory.GetFiles(root,"*.not-sent",SearchOption.AllDirectories).Length==1);
            Pass(fault+" 未交付");
        }
        foreach(var fault in new[]{"乱序重复","错会话","错服务","错目标","多响应","不完整","无空闲证据","身份错误","丢失"})
        {
            var p=new FixturePort();
            await using var w=await Start(p,capacity:fault=="丢失"?1:64);
            p.Filter=r=>
            {
                if(fault=="乱序重复")
                {
                    p.Stream.DeliverFixture(r with {Request=r.Request with {Phase=0},Complete=false});
                    p.Stream.DeliverFixture(r);
                    return r;
                }
                if(fault=="丢失" && r.Request.Phase==1)
                {
                    w.Change(w.Bus,()=>{p.Stream.DeliverFixture(r);p.Stream.DeliverFixture(r);});
                    return null;
                }
                if(r.Request.Phase==1 && fault=="无空闲证据") return r with {Vacant=false};
                if(r.Request.Phase!=2) return r;
                return fault switch
                {
                    "错会话"=>r with {Request=r.Request with {Session=Guid.NewGuid()}},
                    "错服务"=>r with {Request=r.Request with {Service=地址写入}},
                    "错目标"=>r with {Source=0x1103},
                    "多响应"=>r with {Responders=2},
                    "不完整"=>r with {Complete=false},
                    "身份错误"=>r with {Identity="SIM-02"},
                    _=>r
                };
            };
            var result=await w.ExecuteManagementAsync(Plan(w),true);
            Check(fault=="乱序重复" ? result.State==回读确认成功 && Writes(p)==1 :
                result.State!=回读确认成功 && Writes(p)==0,result.Evidence);
            if(fault=="丢失") Check(p.Stream.ManagementLoss>0);
            Pass(fault);
        }
        {
            var p=new FixturePort();
            await using var w=await Start(p);
            ManagementReply? delayed=null;
            p.Filter=r=>{delayed=r;return null;};
            var first=w.ExecuteManagementAsync(Plan(w),true);
            Check((await w.ExecuteManagementAsync(Plan(w),true)).State==请求被拒绝);
            Check(!(await w.SendAsync(new(w.Current!,Service.组读,"1/1/1"))).Submitted);
            Check(!w.RequestMode(w.Current!,Mode.BusMonitor,true));
            Check((await first).State==通信超时 && p.Requests.Count==1);
            p.Filter=r=>{p.Stream.DeliverFixture(delayed! with {Complete=false});return r;};
            Check((await w.ExecuteManagementAsync(Plan(w,ManagementAction.核对目标),true)).State==已响应);
            Pass("跨步互斥、组读拒绝、模式拒绝及迟到隔离");
        }
        // 首次提交、两次交换各三次取时、重识别后、刷盘后。
        foreach (int edge in new[]{1,8,9})
        {
            var clock=new PhaseTime { ExpireOn=edge };
            string folder=Home();
            var p=new FixturePort();
            await using var w=await Start(p,folder,clock);
            var plan=Plan(w);
            clock.Active=true;
            var result=await w.ExecuteManagementAsync(plan,true);
            Check(result.State==请求被拒绝 && result.Evidence.Contains("过期") &&
                !result.Pending && clock.Call==edge && p.Requests.Count==(edge==1 ? 0 : 2) && Writes(p)==0,result.Evidence);
            if(edge==9) Check(Directory.GetFiles(folder,"*.not-sent",SearchOption.AllDirectories).Length==1);
            clock.Active=false;
            Check((await w.ExecuteManagementAsync(plan,true)).State==请求被拒绝 && Writes(p)==0);
            Pass($"提交时限检查点 {edge} 到界拒绝且不可复用");
        }
        foreach(var fault in new[]{"断线","取消","回读错误","仅确认","旧址冲突","交付后过期"})
        {
            string folder=Home();
            var p=new FixturePort();
            using var cancel=new CancellationTokenSource();
            var clock=new LabTime();
            await using(var w=await Start(p,folder,fault=="交付后过期" ? clock : null))
            {
                p.Claimed=q=>
                {
                    if(q.Service!=地址写入) return;
                    if(fault=="断线") p.Disconnect.TrySetException(new IOException("模拟中断"));
                    if(fault=="取消") cancel.Cancel();
                    if(fault=="交付后过期") clock.Now=60000;
                };
                p.Filter=r=>r.Request.Phase switch
                {
                    3 when fault is "断线" or "仅确认"=>null,
                    4 when fault=="回读错误"=>r with {Identity="SIM-02"},
                    5 when fault=="旧址冲突"=>r with {Responders=1},
                    _=>r
                };
                var result=await w.ExecuteManagementAsync(Plan(w),true,cancel.Token);
                Check(result.State==结果不确定 && result.Pending && Writes(p)==1,result.Evidence);
                if(fault=="交付后过期") Check(result.Evidence.Contains("可能已执行") &&
                    result.Evidence.Contains("过期") && !result.Evidence.Contains("未交付") && p.Requests.Count==3);
            }
            var next=new FixturePort();
            await using var reopened=await Start(next,folder);
            Check(next.Requests.Count==0);
            var retry=await reopened.ExecuteManagementAsync(Plan(reopened),true);
            Check(retry.State==需要人工恢复 && next.Requests.Count==0);
            var recovered=await reopened.ExecuteManagementAsync(Plan(reopened,ManagementAction.只读恢复),true);
            Check(recovered.State==回读确认成功 && !recovered.Pending && Writes(next)==0 &&
                next.Requests.Count==2,recovered.Evidence);
            Pass(fault+" 重启后仅显式只读核对");
        }
        {
            var p=new FixturePort();
            var folder=Home();
            await using var w=await Start(p,folder);
            string path=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"Transactions-Sim")).FullName,
                Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes("SIM-01"))+".pending");
            File.WriteAllText(path,"{");
            Check((await w.ExecuteManagementAsync(Plan(w),true)).State==需要人工恢复);
            Check((await w.ExecuteManagementAsync(Plan(w,ManagementAction.只读恢复),true)).State==需要人工恢复);
            Check(File.ReadAllText(path)=="{" && p.Requests.Count==0);
            Pass("中断残缺意图二次启动保护");
        }
        {
            var editor=Manual(FilePath("独立工程.knxwork"));
            var dev=editor.Current!.Data.Nodes.Single(x=>x.Kind==Kind.设备);
            var review=new AddressReview(editor.Current!,dev.Id,null);
            var change=new LocalAddressChange(editor,review,"1.1.2");
            Check(!change.Apply(false) && !editor.Dirty);
            Reject(()=>change.Apply(true));
            var stale=new LocalAddressChange(editor,review,"1.1.3");
            Check(new LocalAddressChange(editor,review,"1.1.4").Apply(true));
            Reject(()=>stale.Apply(true));
            Check(editor.Current!.Get(dev.Id).Number==4);
            editor.Apply(editor.Undo(),true);
            Check(editor.Current!.Get(dev.Id).Number==1);
            Pass("独立工程预览、过期确认和撤销");
        }
        {
            var p=new FixturePort();
            await using var w=await Start(p);
            p.Filter=r=>r.Request.Phase switch
            {
                2=>r with {Responders=2},
                3=>r with {Responders=0,Identity=""},
                _=>r
            };
            var scan=w.PreviewManagement(id,"SIM-01",ManagementAction.范围扫描,"1.1.3");
            Check(p.Requests.Count==0 && scan.Preview.Contains("1.1.1 ～ 1.1.3"));
            var report=await w.ExecuteManagementAsync(scan,true);
            Check(report.State==已响应 && report.Evidence.Contains("响应地址 2，冲突 1") &&
                p.Requests.Select(x=>(int)x.Address).SequenceEqual([0x1101,0x1102,0x1103]) && Writes(p)==0);
            Pass("显式范围、顺序、汇总与零写入");
        }
        {
            var p=new FixturePort();
            await using var w=await Start(p);
            using var cts=new CancellationTokenSource();
            p.Claimed=_=>cts.Cancel();
            var scan=w.PreviewManagement(id,"SIM-01",ManagementAction.范围扫描,"1.1.5");
            Check((await w.ExecuteManagementAsync(scan,true,cts.Token)).State==用户取消 &&
                p.Requests.Count==1 && Writes(p)==0);
            Pass("扫描中止不再交付后续地址");
        }
        Check(passed==45);
        Console.WriteLine($"M12 管理事务专项 {passed}/45");
    }
}
