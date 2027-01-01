using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static void TraceReview()
    {
        Test("F04 父行未接收、伪造编号、替换关联或缺失父链均拒绝，原行可继续", () =>
        {
            var d=Make();
            using var run=Start(d);
            var page=new GroupEvents();
            page.Attach(run.EventStream,null);
            Write(run,d.Ports[0],1);
            var e=Events(run);
            page.Append([e[1],e[2],e[3]]);
            Check(page.Count==0 && page.Rejected==3);
            page.Append([e[0]]);
            page.Append([e[1] with { Cause=new(run.Run,1) }, e[1] with { Cause=null },
                e[1] with { Correlation=Guid.NewGuid() }, e[1] with { Id=new(run.Run,2) },
                e[1] with { Cause=e[2].Id }, e[2] with { Cause=e[0].Id }]);
            Check(page.Rejected==9 && page.Count==1);
            page.Append(e[1..]);
            Check(page.Count==4 && page.Rows[0]==e[3]);
        });
        Test("F04 父行因捕获污染被拒时，派生行不能补造先前因果", () =>
        {
            var d=Make();
            using var run=Start(d);
            var page=new GroupEvents();
            page.Attach(run.EventStream,null);
            Write(run,d.Ports[0],1);
            var e=Events(run);
            page.Append([e[0] with {Capture=new(Guid.NewGuid(),1)}, ..e.Skip(1)]);
            Check(page.Rejected==4 && page.Count==0);
            Write(run,d.Ports[0],0);
            page.Append(Events(run));
            Check(page.Count==4 && page.Rows[0].Value?.Number==0);
        });
        foreach (bool clear in new[] {false,true})
        {
            Test($"F04 延迟父行{(clear ? "手动清除" : "万条覆盖")}后仍可验证，冻结及筛选保持", () =>
            {
                var late=Make() with {DelayMs=800};
                var hot=Make(n:2);
                using var run=new Simulator(Set(late,hot),capacity:16000);
                var page=new GroupEvents();
                page.Attach(run.EventStream,null);
                Write(run,late.Ports[0],1);
                var first=Events(run).Single();
                page.Append([first]);
                if (clear) page.Clear.Execute(null);
                for (int i=0;i<2501;i++) Write(run,hot.Ports[0],i%2);
                page.Frozen=true;
                page.Append(Events(run));
                Check(page.Count==10000 && page.Overwritten==(clear ? 4 : 5));
                page.Filter=late.Name;
                run.Advance(800);
                var tail=Events(run);
                Check(tail[0].Cause==first.Id && tail.All(e=>e.Correlation==first.Correlation));
                page.Append([tail[0] with {Cause=new(run.Run,first.Id.Sequence)}]);
                foreach (var row in tail) page.Append([row]);
                page.Frozen=false;
                Check(page.Rows.Length==3 && page.Rows[0].Kind==EventKind.模拟反馈 &&
                    page.Overwritten==(clear ? 7 : 8) && page.Rejected==1);
            });
        }
        Test("F04 延迟多通道过渡的取消和反馈均能在跨批清除后校验", () =>
        {
            var d=Make(DeviceKind.RGB) with {FadeMs=500};
            using var run=Start(d);
            var page=new GroupEvents();
            page.Attach(run.EventStream,null);
            Write(run,d.Ports[2],80); Write(run,d.Ports[5],3200);
            page.Append(Events(run));
            run.Advance(100);
            page.Clear.Execute(null);
            Write(run,d.Ports[2],30); page.Append(Events(run));
            run.Advance(500); page.Append(Events(run));
            Check(page.Rejected==0 && page.Rows.Count(e=>e.Quality==Quality.已取消)==1 &&
                page.Rows.Count(e=>e.Kind==EventKind.模拟反馈)==3);
        });
        Test("F04 单次附加、释放、清除及 2048 次重启后均拒旧运行和迟到行", () =>
        {
            var d=Make();
            var page=new GroupEvents();
            using var run=Start(d);
            page.Attach(run.EventStream,null);
            Reject(()=>new GroupEvents().Attach(run.EventStream,null));
            Write(run,d.Ports[0],1);
            var rows=Events(run);
            run.Dispose(); page.Append(rows);
            Check(page.Count==0 && page.Rejected==4);
            page.Detach(run.Run);
            for (int i=0;i<2048;i++)
            {
                using var next=Start(d);
                page.Attach(next.EventStream,null);
                page.Detach(next.Run);
            }
            page.Clear.Execute(null);
            Reject(()=>page.Attach(run.EventStream,null));
            using var last=Start(d);
            page.Attach(last.EventStream,null);
            page.Append(rows);
            Write(last,d.Ports[0],0); page.Append(Events(last));
            Check(page.Count==4 && page.Rejected==4);
        });
    }
}
