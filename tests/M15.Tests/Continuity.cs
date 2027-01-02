using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Linkage;
using Knx.Simulation;

internal static partial class Program
{
    private static async Task Continuity()
    {
        var f = new Inputs();
        var c = Profiles.Create(DeviceKind.开关,"开关 C","2.1.3");
        c = c with { DelayMs = 150, Ports = [.. c.Ports.Select(p =>
            p with { Group = p.Writable ? f.Feedback.Group : "2/1/31" })] };
        var catalog = new Catalog(f.Project,Configuration.Empty.Add(f.Lamp).Add(c));
        var output = catalog.Points.Values.Single(p => p.Owner.Id == c.Id && p.Report).Key;
        var ab = catalog.Map(f.A,f.Power,Flow.实物至虚拟);
        var ca = catalog.Map(output,f.A,Flow.虚拟至实物);
        Boundary boundary = new(Directory.CreateDirectory(Path.Combine(Root.FullName,"时序")).FullName,Fence,() => true);
        await using var triangle = await LinkageRun.StartAsync(catalog,FleetMode.混合,boundary,[ab,ca],Start);
        Require(triangle.Authorize(ab.Id,true) && triangle.Authorize(ca.Id,true));
        Require(triangle.Inject(triangle.Run,On()));
        await triangle.FlushAsync();
        triangle.Advance(149);
        Require(triangle.State(output).Simulated == null);
        triangle.Advance(1);
        await triangle.FlushAsync();
        var b = triangle.State(f.Feedback).Simulated;
        var end = triangle.State(output).Simulated;
        Row("三设备延时闭环","实物替身A→虚灯B→虚开关C→A，C延时150ms","1/1/True/1/0/0/0",
            $"{b?.Value?.Number}/{end?.Value?.Number}/{b?.Correlation == end?.Correlation}/{triangle.Loops}/{triangle.Pending}/{triangle.Calls}/{triangle.Tx}",triangle);
        for (int i=0;i<128;i++) Require(triangle.Inject(triangle.Run,On()));
        await triangle.FlushAsync();
        triangle.Advance(150);
        await triangle.FlushAsync();
        Row("高频同值独立事件","同源同组同值128次，无重复位","129/129/0/0/0",
            $"{triangle.History.Where(x=>x.Stage == Stage.被动反馈).Select(x=>x.Correlation).Distinct().Count()}/{triangle.Loops}/{triangle.Pending}/{triangle.Scheduled}/{triangle.Tx}",triangle);

        // 同一会话、同一时间戳。旧捕获已在核心缓冲中，业务尚未拉取。
        var session = new Session("缓存测试",Guid.NewGuid(),Origin.Online,Mode.Link,1,Capabilities.ForSample(Mode.Link));
        var group = new MonitorBuffer(MonitorKind.Group);
        group.SetRecording(true);
        void Feed(ulong sequence,int bit)
        {
            var sample = new Sample("合成缓存",0,0,Knx.Core.Contracts.Direction.RX,RawFormat.cEMI,[.. On(1,bit)],"","","");
            var frame = FrameDecoder.Decode(new(session,sequence,sample,Start,0,"合成",1000));
            group.Append(frame,SampleInterpretation.From(frame,false));
        }
        bool broken = false;
        var passive = new PassiveSource(session,() => broken ? throw new IOException("快照故障") : group.Snapshot(false));
        await using var buffered = await LinkageRun.StartAsync(catalog,FleetMode.混合,boundary with { Passive = passive },[ab],Start);
        var owner = catalog.Points[f.A].Owner;
        Feed(1,1);
        Require(buffered.Authorize(ab.Id,true));
        buffered.Advance(0);
        Row("授权前缓存","同毫秒先收后批，保留观测","1/0/0",
            $"{buffered.State(f.A).Actual?.Capture?.Sequence}/{buffered.Pending}/{buffered.Calls}",buffered);
        Feed(2,1);
        buffered.Advance(0);
        await buffered.FlushAsync();
        Row("授权后同值","相同来源与时刻，序号2","2/1/0",
            $"{buffered.State(f.A).Actual?.Capture?.Sequence}/{buffered.State(f.Feedback).Simulated?.Value?.Number}/{buffered.Tx}",buffered);
        buffered.SetOnline(owner,false);
        Feed(3,0);
        buffered.SetOnline(owner,true);
        buffered.Advance(0);
        Row("离线期缓存","恢复后才拉取序号3","未知/2/False/0",
            $"{buffered.State(f.A).Health}/{buffered.State(f.A).Actual?.Capture?.Sequence}/{buffered.Allowed(ab.Id)}/{buffered.Pending}",buffered);
        Require(buffered.Authorize(ab.Id,true));
        Feed(4,0);
        buffered.Advance(0);
        await buffered.FlushAsync();
        Row("恢复后新捕获","重新授权，序号4","在线/4/0/0",
            $"{buffered.State(f.A).Health}/{buffered.State(f.A).Actual?.Capture?.Sequence}/{buffered.State(f.Feedback).Simulated?.Value?.Number}/{buffered.Tx}",buffered);
        buffered.Revoke(ab.Id);
        broken = true;
        Row("授权时快照不可读","读取许可起点抛错","False/False/False/0",
            $"{buffered.Authorize(ab.Id,true)}/{buffered.Active}/{buffered.Allowed(ab.Id)}/{buffered.Pending}",buffered);

        await using var r = await LinkageRun.StartAsync(f.Catalog,FleetMode.混合,boundary,[ab],Start);
        Require(r.Request(f.A,1,true));
        await r.FlushAsync();
        var target = r.State(f.A).Target!.Id;
        r.Advance(50);
        Require(r.Authorize(ab.Id,true));
        Row("迟到的授权前输入","来源早于授权，无捕获序号","True/1/0",
            $"{r.Inject(r.Run,On(),Start)}/{r.State(f.A).Fixture?.Value?.Number}/{r.Pending}",r);
        r.SetOnline(owner,false);
        r.Advance(50);
        r.SetOnline(owner,true);
        Row("离线期迟到","来源早于恢复50ms","False/未知/1",
            $"{r.Inject(r.Run,On(1,0),Start.AddMilliseconds(50))}/{r.State(f.A).Health}/{r.State(f.A).Fixture?.Value?.Number}",r);
        Row("恢复后回指旧目标","同一运行离线前请求","False/未知/0",
            $"{r.Inject(r.Run,On(),responseTo:target)}/{r.State(f.A).Health}/{r.Pending}",r);
    }
}
