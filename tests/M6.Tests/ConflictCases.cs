using Knx.Application;
using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Application.DiagnosticState;
using static Knx.Application.ManagementAction;
using static Knx.Core.Contracts.ManagementService;

internal static partial class Program
{
    // 复用 A 的适配器和接收路径，成对替换输入顺序。所有用例跑完再断言，便于旧版对照。
    private static async Task ConflictCases()
    {
        string file=FilePath("冲突.knxwork");
        var source=Manual(file);
        Guid id=source.Current!.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        source.Close();
        int passed=0, total=0;
        void Verify(bool ok,string name,ManagementResult result,FixturePort port)
        {
            total++;
            if (ok) passed++;
            Console.WriteLine($"F02 {(ok?"通过":"失败")} {name} · {result.State} · 请求 {port.Requests.Count} 写入 {Writes(port)} 未决 {result.Pending}");
            if (!ok) Console.WriteLine(result.Evidence.Split('\n')[^1]);
        }
        static int Writes(FixturePort p)=>p.Requests.Count(x=>x.Service==地址写入);
        async Task<OnlineWorkspace> Open(FixturePort p,string home)
        {
            var w=new OnlineWorkspace(p,new(Transport.Usb,"模拟"),64,maxRetries:0){ManagementFolder=home};
            w.Projects.Editor.Open(file);
            w.Connect();
            await WaitForRecording(w);
            w.EnableManagementSimulation(true);
            return w;
        }
        ManagementPlan Preview(OnlineWorkspace w,ManagementAction action=模拟改址) =>
            w.PreviewManagement(id,"SIM-01",action,action==核对目标?"1.1.1":"1.1.2");
        static ManagementReply Conflict(ManagementReply r)=>r.Request.Service switch
        {
            地址占用=>r with {Vacant=false,Identity="SIM-02",Responders=1},
            编程识别=>r with {Programming=false},
            地址写入=>r with {Complete=false},
            _=>r with {Identity="SIM-02"}
        };
        string Home()=>FilePath("冲突-"+Guid.NewGuid().ToString("N"));
        static void Pair(FixturePort p,int phase,int order,Func<ManagementReply,ManagementReply> change)
        {
            p.Filter=r=>
            {
                if(r.Request.Phase!=phase) return r;
                var other=order==2 ? r with {} : change(r);
                p.Stream.DeliverFixture(order==1 ? other : r);
                return order==1 ? r : other;
            };
        }
        string[] labels=["正常先到","冲突先到","相同重复"];
        for(int phase=1;phase<=5;phase++)
        for(int order=0;order<3;order++)
        {
            var p=new FixturePort();
            string home=Home();
            await using var w=await Open(p,home);
            Pair(p,phase,order,Conflict);
            var plan=Preview(w);
            var result=await w.ExecuteManagementAsync(plan,true);
            bool ok=order==2
                ? result.State==回读确认成功 && !result.Pending && Writes(p)==1 && p.Requests.Count==5
                : phase<3
                    ? result.State==请求被拒绝 && !result.Pending && Writes(p)==0
                    : result.State==结果不确定 && result.Pending && Writes(p)==1;
            if(order!=2) ok &= result.Evidence.Contains("应答冲突") && p.Requests.Count==phase &&
                !Directory.GetFiles(home,"*.verified",SearchOption.AllDirectories).Any();
            int count=p.Requests.Count;
            ok &= (await w.ExecuteManagementAsync(plan,true)).State==请求被拒绝 && count==p.Requests.Count;
            Verify(ok && !w.Projects.Editor.Dirty && w.Tx==0 && w.Rx==0,
                $"阶段 {phase} {labels[order]}",result,p);
        }
        foreach(var action in new[]{核对目标,范围扫描})
        for(int order=0;order<3;order++)
        {
            var p=new FixturePort();
            await using var w=await Open(p,Home());
            Pair(p,1,order,r=>r with {Responders=2});
            var result=await w.ExecuteManagementAsync(Preview(w,action),true);
            Verify(Writes(p)==0 && !result.Pending && (order==2 ? result.State==已响应 :
                result.State==请求被拒绝 && p.Requests.Count==1 && result.Evidence.Contains("应答冲突")),
                $"{action} {labels[order]}",result,p);
        }
        for(int phase=1;phase<=2;phase++)
        for(int order=0;order<3;order++)
        {
            string home=Home();
            var initial=new FixturePort();
            initial.Filter=r=>r.Request.Phase==4 ? r with {Identity="SIM-03"} : r;
            await using(var first=await Open(initial,home))
                Check((await first.ExecuteManagementAsync(Preview(first),true)).Pending && Writes(initial)==1);
            string path=Directory.GetFiles(home,"*.pending",SearchOption.AllDirectories).Single();
            var before=File.ReadAllBytes(path);
            var p=new FixturePort();
            await using var w=await Open(p,home);
            Pair(p,phase,order,Conflict);
            var result=await w.ExecuteManagementAsync(Preview(w,只读恢复),true);
            bool ok=order==2 ? result.State==回读确认成功 && !result.Pending :
                result.State==需要人工恢复 && result.Pending && result.Evidence.Contains("应答冲突") &&
                File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(before) &&
                (await w.ExecuteManagementAsync(Preview(w),true)).State==需要人工恢复 && p.Requests.Count==phase;
            Verify(ok && Writes(p)==0,$"恢复 {phase} {labels[order]}",result,p);
        }
        Console.WriteLine($"M12-F02 顺序专项 {passed}/{total}");
        Check(total==27 && passed==total);
    }
}
