using Knx.Core.Contracts;
using Knx.Events;
using Knx.Linkage;
using Knx.Simulation;

internal static partial class Program
{
    private static async Task Forwarding()
    {
        var f = new Inputs();
        var a = f.Catalog.Map(f.A,f.Power,Flow.实物至虚拟);
        var b = f.Catalog.Map(f.Feedback,f.A,Flow.虚拟至实物);
        var cross = f.Catalog.Map(f.Feedback,f.B,Flow.虚拟至实物);
        var mirror = f.Catalog.Map(f.A,f.Feedback,Flow.仅反馈);
        await using var run = await Run(f,maps:[a,b,cross,mirror]);
        Require(run.Inject(run.Run,On()));
        Row("默认关闭","A开","0/0/False",$"{run.Pending}/{run.Tx}/{run.Allowed(a.Id)}",run);
        Require(run.Authorize(a.Id,true));
        Row("逐向授权","单授权","True/False/False",$"{run.Allowed(a.Id)}/{run.Allowed(b.Id)}/{run.Authorize(b.Id,false)}",run);
        Require(run.Authorize(b.Id,true) && run.Authorize(cross.Id,true));
        Require(run.Inject(run.Run,On()));
        await run.FlushAsync();
        Row("实虚实与交叉","A→B→A及另一设备","1/2/0/0",$"{run.Simulated(f.Lamp.Output(Channel.电源).Id).Number}/{run.Loops}/{run.Pending}/{run.Tx}",run);
        var message = Guid.NewGuid();
        Require(run.Request(f.Power,0,message:message));
        await run.FlushAsync();
        Row("同ID","重复输入","False/2",$"{run.Request(f.Power,0,message:message)}/{run.Tx}",run);
        var target = run.State(f.A).Target!.Id;
        Require(run.Inject(run.Run,On(1,0),responseTo:target));
        Row("虚实虚","虚拟→A→原对象","3/0/2",$"{run.Loops}/{run.Pending}/{run.Tx}",run);
        Require(run.Request(f.Power,0) && run.Request(f.Power,0));
        await run.FlushAsync();
        Row("独立相同控制","关两次各两路","6/6",$"{run.Tx}/{run.History.Count(e => e.Stage == Stage.发送结果)}",run);
        run.Revoke(a.Id,disable:true);
        Require(run.Authorize(mirror.Id,true));
        Require(run.Inject(run.Run,On()));
        await run.FlushAsync();
        Row("单向反馈","对照开而模拟关","1/0/6",$"{run.State(f.Feedback).Mirror?.Value?.Number}/{run.State(f.Feedback).Simulated?.Value?.Number}/{run.Tx}",run);
        run.Revoke(mirror.Id,remove:true);
        Row("独立停用删除","停a删对照","False/3/True",$"{run.Authorize(a.Id,true)}/{run.Routes.Length}/{run.Allowed(b.Id)}",run);
        Row("DPT错配","开关至亮度","拒绝",Rejected(() => f.Catalog.Map(f.A,f.Dim,Flow.实物至虚拟)));
        Row("方向错配","输出作输入","拒绝",Rejected(() => f.Catalog.Map(f.A,f.Feedback,Flow.实物至虚拟)));
        var chain = new Inputs(period:1000);
        var c = chain.Catalog.Map(chain.A,chain.Power,Flow.实物至虚拟);
        var d = chain.Catalog.Map(chain.Feedback,chain.A,Flow.虚拟至实物);
        var e = chain.Catalog.Map(chain.Motion,chain.B,Flow.虚拟至实物);
        await using var loop = await Run(chain,maps:[c,d,e]);
        Require(loop.Authorize(c.Id,true) && loop.Authorize(d.Id,true) && loop.Authorize(e.Id,true));
        for (int i=1;i<=4;i++)
        {
            loop.Advance(1000);
            await loop.FlushAsync();
            Require(loop.Inject(loop.Run,On(1,i%2)));
            await loop.FlushAsync();
        }
        Row("周期多级回环","C→虚灯→A→虚灯及C→B，4周期","8/4/0",$"{loop.Tx}/{loop.Loops}/{loop.Pending}",loop);
        Row("追踪闭合","模拟父事件+业务父事件","True",loop.History.All(x =>
            x.Id.Run == loop.Run && (x.Parent == null || loop.History.Any(y => x.Parent == y.Id &&
            y.Correlation == x.Correlation && y.Id.Sequence < x.Id.Sequence)) &&
            (x.Simulation?.Cause == null || loop.History.Any(y => y.Simulation?.Id == x.Simulation.Cause))).ToString(),loop);
    }

    private static async Task Protection()
    {
        var f = new Inputs();
        var route = f.Catalog.Map(f.Feedback,f.A,Flow.虚拟至实物,250);
        foreach (var kind in new[] { "撤权再授权","停用","解除引用","工程修订","接口断开","事务进入后退出","离线再上线","过期","切换模式" })
        {
            bool valid = true;
            await using var run = await Run(f,maps:[route],current:() => valid);
            Require(run.Authorize(route.Id,true) && run.Request(f.Power,1));
            await run.FlushAsync();
            Require(run.Pending == 1);
            switch (kind)
            {
                case "撤权再授权": run.Revoke(route.Id); Require(run.Authorize(route.Id,true)); break;
                case "停用": run.Revoke(route.Id,disable:true); break;
                case "解除引用": run.Revoke(route.Id,remove:true); break;
                case "工程修订": valid = false; break;
                case "接口断开": run.Stop("断开"); break;
                case "事务进入后退出": using (Fence.Enter()) { } break;
                case "离线再上线":
                    var a = f.Catalog.Points[f.A].Owner;
                    run.SetOnline(a,false); run.SetOnline(a,true); break;
                case "过期": run.Advance(3250); break;
                case "切换模式": run.Stop("模式变更"); break;
            }
            run.Advance(250);
            await run.FlushAsync();
            Row(kind,"待交付时变更","0/0/0",$"{run.Calls}/{run.Tx}/{run.Pending}",run);
        }
        foreach (var kind in new[] { "撤销方向","停止","启动编程","取消" })
        {
            var map = route with { DelayMs = 0 };
            await using var run = await Run(f,maps:[map]);
            Require(run.Authorize(map.Id,true) && run.Request(f.Power,1));
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel = new CancellationTokenSource();
            int turn = 0;
            run.BeforeDelivery = () =>
            {
                if (++turn < 2) return Task.CompletedTask;
                entered.SetResult();
                return release.Task;
            };
            var task = run.FlushAsync(cancel.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var scope = kind == "启动编程" ? Fence.Enter() : null;
            if (kind == "撤销方向") run.Revoke(map.Id);
            if (kind == "停止") run.Stop();
            if (kind == "取消") cancel.Cancel();
            release.SetResult();
            await task;
            Row("交付竞争"+kind,"异步屏障后继续","0/0/0/1",$"{run.Calls}/{run.Tx}/{run.Pending}/{run.Cancelled}",run);
        }
        await using var pure = await Run(f,FleetMode.纯模拟,[route]);
        Require(pure.Request(f.Power,1));
        await pure.FlushAsync();
        Row("纯模拟正式入口","读写授权及反馈注入","False/False/False/False/0/0/0",
            $"{pure.Request(f.A,1,true)}/{pure.Request(f.A,null,true)}/{pure.Authorize(route.Id,true)}/{pure.Inject(pure.Run,On())}/{pure.Calls}/{pure.Claims}/{pure.Tx}",pure);
        await using var next = await Run(f,maps:[route]);
        Row("旧运行","旧id及许可","False/False/0",$"{next.Inject(pure.Run,On())}/{next.Allowed(route.Id)}/{next.Tx}",next);
        Row("主动未确认","隔离写","False/0",$"{next.Request(f.A,1)}/{next.Calls}",next);
    }
}
