using Knx.Application;
using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Application.DiagnosticState;
using static Knx.Core.Contracts.ManagementService;

internal static partial class Program
{
    // 在提交许可核对时确定性插入一条迟到应答，无需依赖调度延迟。
    private sealed class BoundaryClock : TimeProvider
    {
        public Action? OnCheck;
        public override long GetTimestamp()
        {
            Interlocked.Exchange(ref OnCheck,null)?.Invoke();
            return base.GetTimestamp();
        }
    }

    private static async Task BoundaryCases()
    {
        int passed=0;
        string file=FilePath("应答批次.knxwork");
        var editor=Manual(file);
        Guid id=editor.Current!.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        editor.Close();
        async Task<OnlineWorkspace> Start(FixturePort port,BoundaryClock? clock=null)
        {
            var w=new OnlineWorkspace(port,new(Transport.Usb,"模拟"),64,maxRetries:0)
            {
                ManagementFolder=FilePath("边界-"+Guid.NewGuid().ToString("N")),
                ManagementTime=clock ?? TimeProvider.System
            };
            w.Projects.Editor.Open(file);
            w.Connect();
            await WaitForRecording(w);
            w.EnableManagementSimulation(true);
            return w;
        }
        ManagementPlan Plan(OnlineWorkspace w)=>w.PreviewManagement(id,"SIM-01",ManagementAction.模拟改址,"1.1.2");
        static int Writes(FixturePort p)=>p.Requests.Count(q=>q.Service==地址写入);
        void Pass(string name)=>Console.WriteLine($"F02 边界通过 {++passed} · {name}");

        // SendAsync 已返回且第一条已被原接收端处理，只有本请求的结束标记才能完成该批。
        for(int phase=1;phase<=5;phase++)
        foreach(bool conflict in new[]{false,true})
        {
            var p=new FixturePort();
            await using var w=await Start(p);
            var first=new TaskCompletionSource<ManagementReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            p.Filter=r=>
            {
                if(r.Request.Phase!=phase) return r;
                p.Stream.DeliverFixture(r);
                p.Stream.EndFixtureBatch(r.Request with {Challenge=Guid.NewGuid()});
                first.SetResult(r);
                return null;
            };
            var run=w.ExecuteManagementAsync(Plan(w),true);
            var r=await first.Task.WaitAsync(TimeSpan.FromSeconds(5));
            w.Change(w.Bus,()=>{});
            Check(!run.IsCompleted && p.Requests.Count==phase);
            p.Stream.DeliverFixture(conflict ? r with {Vacant=!r.Vacant} : r with {});
            p.Stream.DeliverFixture(r);
            p.Stream.EndFixtureBatch(r.Request);
            var result=await run;
            Check(!conflict ? result.State==回读确认成功 && !result.Pending && Writes(p)==1 :
                result.Evidence.Contains("应答冲突") && p.Requests.Count==phase &&
                (phase<3 ? result.State==请求被拒绝 && !result.Pending && Writes(p)==0 :
                    result.State==结果不确定 && result.Pending && Writes(p)==1),result.Evidence);
            Pass($"分批 {phase} · 冲突 {conflict}");
        }
        // 先前步骤已正常结束。后续领取时再收到同一请求的相反证据，不能借切换步骤丢掉。
        foreach(var (from,to) in new[]{(1,3),(2,3),(1,4),(3,4),(4,5)})
        foreach(bool duringCheck in new[]{false,true})
        {
            var p=new FixturePort();
            var clock=new BoundaryClock();
            await using var w=await Start(p,clock);
            ManagementReply? old=null;
            p.Filter=r=>{if(r.Request.Phase==from) old=r;return r;};
            void Inject()=>p.Stream.DeliverFixture(old! with {Responders=2});
            p.Before=n=>{
                if(n!=to) return;
                if(duringCheck) clock.OnCheck=Inject;
                else Inject();
            };
            var result=await w.ExecuteManagementAsync(Plan(w),true);
            Check(result.Evidence.Contains("应答冲突") && p.Requests.Count==to-1 &&
                (to==3 ? result.State==请求被拒绝 && !result.Pending && Writes(p)==0 &&
                    Directory.GetFiles(w.ManagementFolder,"*.not-sent",SearchOption.AllDirectories).Length==1 :
                 result.State==结果不确定 && result.Pending && Writes(p)==1),result.Evidence);
            Pass($"跨步骤 {from} → {to} · 核验期间 {duringCheck}");
        }
        foreach(int phase in new[]{2,5})
        {
            var p=new FixturePort();
            await using var w=await Start(p);
            p.Filter=r=>
            {
                if (r.Request.Phase!=phase) return r;
                p.Stream.DeliverFixture(r);
                return null;
            };
            var result=await w.ExecuteManagementAsync(Plan(w),true);
            Check(phase==2 ? result.State==通信超时 && !result.Pending && Writes(p)==0 :
                result.State==结果不确定 && result.Pending && Writes(p)==1,result.Evidence);
            Pass($"缺结束标记 {phase}");
        }
        Check(passed==22);
        Console.WriteLine($"M12-F02 批次专项 {passed}/22");
    }
}
