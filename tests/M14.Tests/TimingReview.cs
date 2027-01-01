using Knx.Desktop;
using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static void TimingReview()
    {
        foreach (var kind in Enum.GetValues<DeviceKind>().Where(Profiles.IsSensor))
        foreach (int delay in new[] {0,50,100,150,250})
        {
            Test($"F02 {kind} 周期 100、延时 {delay}，推进和只报当前值", () =>
            {
                var d = Make(kind) with { PeriodMs=100, DelayMs=delay, Step=1 };
                var p=d.Ports[0];
                bool binary=Profiles.Spec(p.Channel).Kind==ValueKind.开关;
                using var run=Start(d);
                run.Advance(99);
                run.Pause(); run.Advance(500); run.Resume();
                run.Advance(501+delay);
                var rows=Events(run);
                Check(rows.Where(e=>e.Kind==EventKind.周期变化).All(e=>e.Value==null));
                var feedback=rows.Where(e=>e.Kind==EventKind.模拟反馈).ToArray();
                Check(feedback.Length==6);
                for (int n=1;n<=6;n++)
                    Check(feedback[n-1].Value?.Number==(binary ? n%2 : p.Initial+n) && feedback[n-1].ElapsedMs==n*100+delay);
                using var report=Start(d with {Step=0});
                report.Advance(50);
                Write(report,p,1);
                report.Advance(600+delay);
                var output=Events(report);
                Check(output.Count(e=>e.Kind==EventKind.当前状态)==1);
                Check(output.Count(e=>e.Kind==EventKind.周期上报 && e.Value==null)==(650+delay)/100);
                var sent=output.Where(e=>e.Kind==EventKind.模拟反馈).ToArray();
                Check(sent.Length==7 && sent.All(e=>e.Value?.Number==1));
                Check(State(report,d,p.Channel)==1);
            });
        }

        Test("F02 在途周期与后到手动输入按生效顺序累加，负步长跨下界", () =>
        {
            var d=Make(DeviceKind.温度) with { PeriodMs=100,DelayMs=250,Step=-1 };
            using var run=Start(d);
            run.Advance(150); Write(run,d.Ports[0],-50); run.Advance(400);
            Check(Events(run).Where(e=>e.Kind==EventKind.模拟反馈).Select(e=>e.Value!.Value.Number)
                .SequenceEqual(new decimal[]{19,-50,100,99}));
        });
        Test("F02 无变化触发仍可周期上报，暂停不消耗在途延时", () =>
        {
            var d=Make(DeviceKind.温度) with { PeriodMs=100,DelayMs=150,ReportChanges=false };
            using var run=Start(d);
            run.Advance(50); Write(run,d.Ports[0],25);
            run.Advance(100); run.Pause(); run.Advance(5000);
            Check(State(run,d,Channel.温度)==20 && run.ElapsedMs==150);
            run.Resume(); run.Advance(100);
            Check(Events(run).Single(e=>e.Kind==EventKind.模拟反馈) is { ElapsedMs:250,Value.Number:25 });
        });
        foreach (var failure in new[]{Failure.无响应,Failure.超时,Failure.离线})
        {
            Test($"F02 {failure} 取消旧周期，恢复从当前时刻重新计期", () =>
            {
                var d=Make(DeviceKind.湿度) with { PeriodMs=100,DelayMs=250,Step=1,TimeoutMs=300 };
                using var run=Start(d);
                run.Advance(220);
                run.SetFault(d.Id,failure);
                run.Advance(1000);
                var rows=Events(run);
                Check(rows.All(e=>e.Kind!=EventKind.模拟反馈) && State(run,d,Channel.湿度)==50);
                if (failure==Failure.离线) Check(run.Scheduled==0);
                if (failure==Failure.超时) Check(rows.Any(e=>e.Kind==EventKind.处理结果 && e.Quality==Quality.超时));
                run.SetFault(d.Id,Failure.正常);
                run.Advance(349); Check(State(run,d,Channel.湿度)==50);
                run.Advance(1); Check(State(run,d,Channel.湿度)==51);
                Check(Events(run).Count(e=>e.Kind==EventKind.模拟反馈)==1);
            });
        }
        Test("F02 停用与删除传感器后无旧任务，旧事件不进入新运行", () =>
        {
            var page=new GroupEvents();
            using var vm=new SimulationViewModel(()=>new(null,()=>true),page,new(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))))
                {NewKind=DeviceKind.温度, Confirm=_=>true};
            vm.Add.Execute(null); vm.Edit.Execute(null);
            vm.Draft!.Period="100"; vm.Draft.Delay="250"; vm.Draft.Step="1";
            vm.Apply.Execute(null); vm.Start.Execute(null);
            vm.Milliseconds="120"; vm.Advance.Execute(null);
            Check(vm.Active && page.Count==1);
            vm.Edit.Execute(null); vm.Draft!.Enabled=false; vm.Apply.Execute(null);
            vm.Pulse();
            Check(!vm.Active && !vm.CanStart && page.Count==1);
            vm.Edit.Execute(null); vm.Draft!.Enabled=true; vm.Apply.Execute(null);
            vm.Start.Execute(null); vm.Advance.Execute(null);
            Check(page.Count==2 && page.Rows[0].Id.Run!=page.Rows[1].Id.Run);
            vm.Delete.Execute(null); vm.Pulse();
            Check(!vm.Active && page.Count==2 && vm.Devices.Count==0);
        });
        Test("F02 移动与两台不同延时开关联动，10000 周期无旧值反转", () =>
        {
            var motion=Bind(Make(DeviceKind.移动),0,"1/1/1") with { PeriodMs=100, DelayMs=150 };
            var a=Bind(Make(n:2),0,"1/1/1") with { DelayMs=75 };
            var b=Bind(Make(n:3),0,"1/1/1") with { DelayMs=175 };
            using var run=Start(motion,a,b);
            run.Advance(50); Write(run,motion.Ports[0],1);
            int changes=0,reports=0;
            for (int i=0;i<10000;i++)
            {
                run.Advance(100);
                var events=Events(run);
                Check(events.Where(e=>e.Kind==EventKind.模拟反馈).All(e=>e.Value?.Number==1));
                changes+=events.Count(e=>e.Kind==EventKind.处理结果 && e.DeviceId!=motion.Id && e.Quality==Quality.正常);
                reports+=events.Count(e=>e.Kind==EventKind.周期上报);
                Check(run.Scheduled<=6);
            }
            Check(changes==2 && reports==10000 && State(run,a,Channel.电源)==1 && State(run,b,Channel.电源)==1);
            run.Dispose();
            Check(run.Scheduled==0 && run.Pending==0);
        });

        foreach (string action in new[] { "释放", "队列溢出", "时钟异常", "离线" })
        {
            Test($"F05 {action} 多通道同停冻结，隔离另一运行，重启按初值", () =>
            {
                var d=Make(DeviceKind.RGB) with { FadeMs=2000 };
                using var other=Start(d);
                using var run=new Simulator(Set(d),capacity:action=="队列溢出" ? 9 : 100,
                    start:action=="时钟异常" ? DateTimeOffset.MaxValue : DateTimeOffset.UnixEpoch);
                Write(run,d.Ports[2],80); Write(run,d.Ports[5],3000); Write(run,d.Ports[7],0xff0000);
                run.Advance(1000); run.Pause(); run.Advance(3000);
                void Frozen()
                {
                    Check(State(run,d,Channel.亮度)==40 && State(run,d,Channel.电源)==1);
                    Check(State(run,d,Channel.色温)==3500 && State(run,d,Channel.RGB)==0xff8080);
                }
                Frozen();
                run.Resume();
                if (action=="释放") run.Dispose();
                else if (action=="离线")
                {
                    run.SetFault(d.Id,Failure.离线);
                    run.Advance(5000);
                    Check(Events(run).All(e=>e.Kind!=EventKind.模拟反馈));
                }
                else
                {
                    Reject(()=>Read(run,d.Ports[1]));
                    Check(run.Mode==RunState.故障 && run.Error!="" && run.Lost==(action=="队列溢出" ? 10 : 9));
                }
                Frozen();
                run.Dispose(); run.Dispose();
                Reject(()=>run.Advance(1));
                Check(run.Scheduled==0 && run.Pending==0 && !run.TryRead(out _) && run.Cancelled==3);
                Frozen();
                using var fresh=Start(d);
                Check(State(fresh,d,Channel.电源)==0 && State(fresh,d,Channel.亮度)==0 &&
                    State(fresh,d,Channel.色温)==4000 && State(fresh,d,Channel.RGB)==0xffffff);
                Write(other,d.Ports[2],70); other.Advance(2000);
                Check(State(other,d,Channel.亮度)==70);
            });
        }
        Test("F05 关闭过渡中止保留亮度与电源，暂停释放无迟到反馈", () =>
        {
            var d=Make(DeviceKind.调光) with {FadeMs=2000};
            using var run=Start(d);
            Write(run,d.Ports[2],80); run.Advance(2000); Write(run,d.Ports[0],0);
            run.Advance(500); run.Pause(); run.Dispose();
            Check(State(run,d,Channel.亮度)==60 && State(run,d,Channel.电源)==1 && run.Scheduled==0 && run.Pending==0);
        });
    }
}
