using Knx.Application;
using Knx.Events;
using Knx.Simulation;

internal static partial class Program
{
    private static void LightBoundaries(Probe port, OnlineWorkspace online)
    {
        // 同一组内混用直接对象及组地址。2500 ms 延时使同刻重复命令先于终点入队。
        foreach (int delay in new[]{0,75,2000,2500})
        foreach (int gap in new[]{0,1000,1999,2000})
        {
            var d = Bind(Lamp(delay:delay),2,"1/1/2");
            using var t = new LightTrial(port,online,d);
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            t.Send(2,80,id:first);
            t.Step(gap);
            t.Send(2,10,true,first,false);
            t.Send(2,80,true,second);
            t.Step(delay);
            t.Sample();
            Check(t.Level == gap * 80m / 2000);
            t.Step(2000-gap);
            var again = t.Rows.Where(e=>e.Correlation==second).ToArray();
            bool beforeEnd = gap < 2000 || delay > gap;
            var quality = beforeEnd ? Quality.过渡中 : Quality.正常;
            bool ok = t.Run.Cancelled == 0 && t.Run.Scheduled == 0 && t.Level == 80 && t.Power == 1 &&
                t.Rows.Count(e=>e.Kind==EventKind.控制请求)==2 && again.Length==6 &&
                again[1].Cause==again[0].Id && again[1].Quality==Quality.重复 &&
                again[1].ElapsedMs==delay+gap && again.Skip(2).All(e=>e.Quality==quality) &&
                again[3].Value?.Number==gap*80m/2000 && again[5].Value?.Number==(gap==0 ? 0 : 1) &&
                t.Completed(Channel.亮度,80,delay+2000,first) && t.Completed(Channel.电源,1,delay+2000,first);
            t.Record($"E-对象与组写-延时{delay}-间隔{gap}",$"80@{delay+2000}",ok,80);
        }
        foreach (var (index,value) in new[]{(5,3200),(7,0xff0000)})
        foreach (int gap in new[]{0,1999,2000})
        {
            var d = Bind(Lamp(),index,"1/1/3");
            using var t = new LightTrial(port,online,d);
            var channel = d.Ports[index].Channel;
            t.Send(index,value,true); t.Step(gap); t.Sample(); t.Send(index,value,true);
            t.Step(2000-gap);
            var feedback = t.Feedback(channel);
            t.Record($"E-{channel}-间隔{gap}",index==5 ? "3200@2000" : "#FF0000@2000",
                feedback.Length==2 && feedback[0].ElapsedMs==gap &&
                feedback[0].Quality==(gap==2000 ? Quality.正常 : Quality.过渡中) &&
                t.Completed(channel,value,2000,t.Rows[0].Correlation) && t.Run.Cancelled==0 &&
                t.Run.Scheduled==0 && t.Rows.Single(e=>e.Quality==Quality.重复).Kind==EventKind.处理结果);
        }

        foreach (int fade in new[]{0,2000})
        {
            using var t = new LightTrial(port,online,Lamp(DeviceKind.调光,65,fade));
            t.Send(0,1); t.Send(0,1); t.Sample();
            Check(t.Level==65 && t.Run.Scheduled==0);
            t.Send(2,37); t.Step(fade); t.Sample();
            t.Send(0,0); t.Send(0,0); t.Step(fade); t.Sample();
            Check(t.Level==0 && t.Power==0);
            t.Send(0,1); t.Send(0,1); t.Step(fade);
            t.Record($"F-稳态开灯与手动记忆-{fade}",$"37@{fade},0@{2*fade},37@{3*fade}",
                t.Level==37 && t.Power==1 && t.Run.Cancelled==0 && t.Run.Scheduled==0 &&
                t.Rows.Count(e=>e.Quality==Quality.重复)==4,37);
        }
        using (var t = new LightTrial(port,online,Lamp(level:80)))
        {
            t.Send(0,0); t.Step(1000); t.Sample();
            t.Send(0,1); t.Send(0,1); t.Step(1000); t.Sample();
            Check(t.Level==60 && t.Power==1);
            t.Step(1000);
            t.Record("F-关灯转开灯","0@2000→80@3000",t.Run.Cancelled==1 && t.Level==80 &&
                t.Feedback(Channel.亮度).Last().Value?.Number==80,80);
        }
        foreach (int gap in new[]{0,1000})
        {
            using var t = new LightTrial(port,online,Lamp());
            t.Send(0,1); t.Step(gap); t.Sample();
            // 当下的插值也是合法的新目标。停止原任务但不创建零距离过渡。
            t.Send(2,t.Level); t.Step(2000);
            t.Record($"F-改为当前值-{gap}",$"100@2000→{gap/20}@{gap}",t.Level==gap/20 &&
                t.Run.Cancelled==1 && t.Run.Scheduled==0 &&
                t.Rows.Last(e=>e.Kind==EventKind.处理结果).Quality==Quality.正常,
                gap==0 ? 100 : 50);
        }
        foreach (int initial in new[]{0,64})
        {
            using var t = new LightTrial(port,online,Lamp(level:initial));
            int target = initial==0 ? 100 : initial;
            if (initial!=0) { t.Send(0,0); t.Step(2000); }
            long start = t.Run.ElapsedMs;
            t.Send(0,1); t.Step(1000); t.Sample();
            Check(t.Level==target/2);
            t.Send(0,0); t.Step(1000); t.Sample();
            Check(t.Level==target/4);
            t.Send(0,0); t.Step(1000);
            t.Record($"F-开灯转关灯-初值{initial}",$"{target}@{start+2000}→0@{start+3000}",
                t.Level==0 && t.Power==0 && t.Run.Cancelled==1 && t.Run.Scheduled==0,target);
        }
        using (var t = new LightTrial(port,online,Lamp(level:80)))
        {
            t.Send(2,30); t.Step(1000); t.Sample(); t.Send(0,1);
            t.Step(1000); t.Sample();
            Check(t.Level==30);
            t.Send(2,0); t.Step(1000); t.Send(0,0); t.Step(1000);
            t.Record("F-降至非零时开灯及绝对零时关灯","30@2000,0@4000",
                t.Level==0 && t.Power==0 && t.Run.Cancelled==0 && t.Run.Scheduled==0,30);
        }
        using (var t = new LightTrial(port,online,Lamp()))
        {
            t.Send(4,2); t.Step(1000); t.Sample();
            t.Send(4,2); t.Step(1000); t.Sample();
            Check(t.Level==50 && t.Run.Cancelled==1);
            t.Step(1000); t.Sample(); Check(t.Level==75);
            t.Send(4,-2); t.Step(1000); t.Send(4,0); t.Sample();
            int count = t.Rows.Count;
            t.Step(3000);
            t.Record("F-连续独立步进与立即停止","50@2000→75@3000,25@5000→停止@4000",
                t.Level==50 && t.Power==1 && t.Rows.Count==count && t.Run.Cancelled==2 &&
                t.Run.Scheduled==0 && t.Feedback(Channel.亮度).Last().Value?.Number==50,50);
        }
        using (var t = new LightTrial(port,online,Lamp()))
        {
            // 同一步码两次限幅后目标相同，仍是独立相对操作。
            t.Send(4,1); t.Step(1000); t.Send(4,1); t.Step(1000); t.Sample();
            Check(t.Level==75 && t.Run.Cancelled==1);
            t.Step(1000);
            t.Record("F-步进限幅仍重算","100@2000→100@3000",t.Level==100 && t.Run.Scheduled==0,100);
        }
        MultiChannel(port,online);
        RepeatedLink(port,online);
    }

    private static void MultiChannel(Probe port, OnlineWorkspace online)
    {
        using (var t = new LightTrial(port,online,Lamp()))
        {
            t.Send(2,80); t.Send(5,3200); t.Send(7,0xff0000); t.Step(1000); t.Sample();
            t.Page.Clear.Execute(null); t.Note("清除历史");
            t.Send(0,1); t.Send(5,3200); t.Send(7,0xff0000);
            Check(t.Run.Scheduled==3 && t.Run.Cancelled==0);
            t.Send(2,20); t.Step(1000); t.Sample();
            Check(t.Level==30 && t.Kelvin==3200 && t.Color==0xff0000 && t.Run.Scheduled==1);
            t.Send(2,20); t.Step(1000);
            t.Page.Frozen=false;
            t.Record("G-多通道重定向及清除后因果","80/3200/#FF0000@2000→20@3000",
                t.Level==20 && t.Power==1 && t.Run.Cancelled==1 && t.Run.Scheduled==0 &&
                t.Page.Rejected==0 && t.Page.Rows.Count(e=>e.Quality==Quality.已取消)==1 &&
                t.Feedback(Channel.亮度).Count(e=>e.Quality==Quality.正常)==1 &&
                t.Feedback(Channel.亮度).Last().ElapsedMs==3000,20);
        }
        using (var t = new LightTrial(port,online,Lamp()))
        {
            t.Send(0,1); t.Step(1000); t.Send(0,1); t.Run.Pause(); t.Note("暂停推进5000");
            t.Step(5000); t.Sample();
            Check(t.Level==50 && t.Run.ElapsedMs==1000);
            t.Run.Resume(); t.Note("恢复"); t.Step(1000);
            t.Record("G-暂停保留原截止点","100@2000",t.Level==100 && t.Run.Cancelled==0 &&
                t.Completed(Channel.亮度,100,2000,t.Rows[0].Correlation),100);
        }
        using (var t = new LightTrial(port,online,Lamp(level:80)))
        {
            t.Send(0,0); t.Step(1000); t.Send(0,0); t.Sample();
            t.Note("停止"); t.Run.Dispose();
            Reject(()=>t.Run.Advance(2000));
            t.Record("G-终止无迟到反馈","0@2000→停止@1000",t.Run.Mode==RunState.停止 &&
                t.Power==1 && t.Level==40 && t.Run.Cancelled==1 && t.Run.Scheduled==0 && !t.Run.TryRead(out _));
        }
        using (var t = new LightTrial(port,online,Lamp(delay:250)))
        {
            t.Send(2,80); t.Step(1000); t.Send(2,80); t.Step(250); t.Sample();
            t.Send(2,80); t.Note("离线"); t.Run.SetFault(t.Light.Id,Failure.离线); t.Drain();
            t.Step(2500); t.Note("恢复"); t.Run.SetFault(t.Light.Id,Failure.正常); t.Drain();
            Check(t.Level==40 && t.Run.Scheduled==0 && t.Run.Cancelled==2);
            t.Send(2,80); t.Step(2250);
            t.Record("G-离线清除过渡和在途重复","80@2250→离线→80@6000",
                t.Level==80 && t.Feedback(Channel.亮度).Single(e=>e.Quality==Quality.正常).ElapsedMs==6000,80);
        }
        using (var t = new LightTrial(port,online,Lamp() with {Fault=Failure.错误反馈}))
        {
            t.Send(0,1); t.Step(1000); t.Sample(); t.Send(0,1); t.Step(1000);
            t.Record("G-错误反馈不污染目标","100@2000",t.Level==100 && t.Power==1 && t.Run.Cancelled==0 &&
                t.Rows.Where(e=>e.Kind==EventKind.模拟反馈).All(e=>e.Quality==Quality.错误反馈) &&
                t.Feedback(Channel.亮度).Last().Value?.Number==0,100);
        }
    }

    private static void RepeatedLink(Probe port, OnlineWorkspace online)
    {
        var follower = Bind(Make(n:3),0,"1/1/2");
        var sourceLamp = Bind(Bind(Lamp(),0,"1/1/1"),1,"1/1/2");
        using (var t = new LightTrial(port,online,sourceLamp,Motion(500),follower))
        {
            t.Signal(0,1); t.Step(1000); t.Sample();
            Check(t.Power==1 && State(t.Run,follower,Channel.电源)==0 &&
                t.Feedback(Channel.电源).Length==2 && t.Feedback(Channel.电源).All(e=>e.Quality==Quality.过渡中));
            t.Step(1000);
            var inputs = t.Rows.Where(e=>e.DeviceId==follower.Id && e.Kind==EventKind.控制请求).ToArray();
            t.Record("H-中间反馈可见且正常终点联动下游开关","100@2000",
                State(t.Run,follower,Channel.电源)==1 && inputs.Length==2 &&
                inputs.All(e=>e.ElapsedMs==2000 && e.Value?.Number==1) && t.Run.Cancelled==0,100);
        }
        using (var t = new LightTrial(port,online,Bind(Lamp(),0,"1/1/1"),Motion(100),Motion(100,index:3)))
        {
            t.Signal(0,1); t.Signal(1,1);
            for (int i=1;i<=10000;i++)
            {
                t.Step(100);
                Check(t.Run.Scheduled==(i<20 ? 3 : 2) && t.Rows.Count==17 + 18*i + (i>=20 ? 4 : 0));
                if (i is 10 or 20) t.Sample();
            }
            t.Record("H-双传感器各一万周期","100@2000",t.Level==100 && t.Power==1 &&
                t.Run.Cancelled==0 && t.Rows.Count(e=>e.Kind==EventKind.周期上报)==20000 &&
                t.Rows.Count(e=>e.Quality==Quality.重复)==20001 && t.Page.Count==10000 &&
                t.Page.Overwritten==t.Rows.Count-10000 && t.Run.Lost==0,100);
        }

        foreach (int delay in new[]{150,2000,2500})
        foreach (bool on in new[]{true,false})
        {
            var lamp = Bind(Lamp(level:on ? 0 : 80,delay:delay),0,"1/1/1");
            var source = Motion(100,on ? 0 : 1,delay:150);
            using var fixedStep = new LightTrial(port,online,lamp,source);
            using var varied = new LightTrial(port,online,lamp,source);
            int target = on ? 100 : 0;
            foreach (var t in new[]{fixedStep,varied})
            {
                t.Signal(0,on ? 1 : 0);
                for (int i=1;i<=60;i++)
                {
                    if (t==fixedStep) t.Step(1000);
                    else { t.Step(137); t.Step(62); t.Step(800); t.Step(1); }
                    Check(t.Run.Scheduled<=30);
                    if (i==3) t.Sample();
                }
            }
            // 关联 GUID 随运行重建，按首次出现的顺序归一，再核对每条事件及其直接父行。
            static IEnumerable<object> Script(LightTrial t)
            {
                Dictionary<Guid,int> identities = [];
                foreach (var e in t.Rows)
                {
                    identities.TryAdd(e.Correlation,identities.Count);
                    yield return (e.Id.Sequence,e.Cause?.Sequence,identities[e.Correlation],e.ElapsedMs,
                        e.ObjectId,e.Kind,e.Quality,e.Value);
                }
            }
            int due = 2150 + delay;
            bool same = Script(fixedStep).SequenceEqual(Script(varied)) && fixedStep.Run.Scheduled==varied.Run.Scheduled;
            foreach (var t in new[]{fixedStep,varied})
            {
                string name = $"H-延时{delay}-{(on ? "开" : "关")}-{(t==fixedStep ? "固定" : "变步")}";
                t.Record(name,$"{target}@{due}",same && t.Level==target && t.Power==(on ? 1 : 0) &&
                    t.Run.Cancelled==0 && t.Completed(Channel.亮度,target,due,t.Rows[0].Correlation) &&
                    t.Completed(Channel.电源,on ? 1 : 0,due,t.Rows[0].Correlation),on ? 100 : 80);
            }
        }
    }
}
