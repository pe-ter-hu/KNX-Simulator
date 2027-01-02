using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Events;
using Knx.Linkage;
using Knx.Offline;
using Knx.Projects;
using Knx.Simulation;
using System.Text.Json;

internal static partial class Program
{
    private static async Task Lighting()
    {
        foreach (var channel in new[] { Channel.色温, Channel.RGB })
        foreach (var reverse in new[] { false,true })
        {
            var f = new Inputs(fade:2000);
            await using var r = await Run(f);
            int target = channel == Channel.色温 ? 3200 : 0xff0000;
            void Writing(bool dim) => Require(dim ? r.Request(f.Dim,80) : r.Request(f.Input(channel),target));
            Writing(!reverse);
            await r.FlushAsync();
            r.Advance(100);
            Writing(reverse);
            await r.FlushAsync();
            r.Advance(900);
            Writing(true); Writing(false);
            await r.FlushAsync();
            r.Advance(1000);
            decimal State(Channel c) => r.Simulated(f.Lamp.Output(c).Id).Number;
            var first = State(reverse ? channel : Channel.亮度);
            r.Advance(100);
            var ids = r.History.Where(x => x.Stage == Stage.控制请求).Select(x => x.Correlation).Distinct().Count();
            Row($"连续{channel}{(reverse ? "先颜色" : "先亮度")}","100ms间隔，1000ms重复，2000及2100取值",
                $"{(reverse ? target : 80)}/80/{target}/4/0",$"{first}/{State(Channel.亮度)}/{State(channel)}/{ids}/{r.Scheduled}",r);
        }
        var x = new Inputs(fade:2000);
        await using var dimmer = await Run(x);
        async Task Write(Endpoint p,int n,int ms)
        {
            Require(dimmer.Request(p,n));
            await dimmer.FlushAsync();
            dimmer.Advance(ms);
        }
        decimal Brightness() => dimmer.Simulated(x.Lamp.Output(Channel.亮度).Id).Number;
        await Write(x.Dim,80,2000);
        await Write(x.Power,0,1000);
        await Write(x.Power,1,2000);
        Row("反向记忆","80→关途中→开","80",Brightness().ToString("0.####"),dimmer);
        await Write(x.Input(Channel.相对调光),-2,1000);
        await Write(x.Input(Channel.相对调光),0,5000);
        Row("步进停止","80减半程，1s停止","55/0",$"{Brightness():0.####}/{dimmer.Scheduled}",dimmer);
        Require(dimmer.Inject(dimmer.Run,Hex("2900BCE01101090202008066")));
        Row("状态分域","实物替身40模拟55","40/55/True",
            $"{dimmer.State(x.Level).Fixture?.Value}/{Brightness():0.####}/{dimmer.State(x.Level).Actual == null}",dimmer);
        var delayed = new Inputs(delay:500);
        var route = delayed.Catalog.Map(delayed.Feedback,delayed.A,Flow.虚拟至实物);
        await using var late = await Run(delayed,maps:[route]);
        Require(late.Authorize(route.Id,true) && late.Request(delayed.Power,1));
        await late.FlushAsync();
        late.Revoke(route.Id);
        Require(late.Authorize(route.Id,true));
        late.Advance(500);
        await late.FlushAsync();
        Row("迟到模拟无旧许可","延时内撤销再授权","0/1",$"{late.Tx}/{late.State(delayed.Feedback).Simulated?.Value?.Number}",late);
        dimmer.Stop();
        Row("停机固化","停止后推进","0/False",$"{dimmer.Scheduled}/{dimmer.Request(x.Dim,90)}",dimmer);
    }

    private static async Task Isolation()
    {
        var f = new Inputs();
        await using var run = await Run(f);
        using var slow = run.Subscribe(3);
        using var broken = run.Subscribe();
        using var good = run.Subscribe(4096);
        for (int i=0;i<2000;i++) Require(run.Inject(run.Run,On(1,i%2)));
        Row("高频与停读","2000帧容量3","2000/1997/0",$"{run.Rx}/{slow.Lost}/{run.Tx}",run);
        int count = 0;
        var status = Rejected(() => broken.Consume(_ => throw new InvalidDataException("消费者异常")));
        good.Consume(_ => ++count);
        Row("订阅故障","单独抛错","拒绝/True/2000/True",$"{status}/{broken.Closed}/{count}/{run.Active}",run);
        foreach (string invalid in new[] { "00", "2900BCE011010901010000","2900BC6011011102010081","2E00BCE011010901010081","29009CE011010901010081" })
            Row("非触发"+invalid,"异常/组读/个体/确认/重复","False/0",$"{run.Inject(run.Run,Hex(invalid))}/{run.Pending}",run);
        for (int i=0;i<LinkageRun.QueueLimit;i++) Require(run.Request(f.A,1,true));
        Row("满队列","第257次","False/256/0",$"{run.Request(f.A,1,true)}/{run.Pending}/{run.Calls}",run);
        run.Stop();
        Row("停止释放","余量及消费者","0/256/True/0",$"{run.Pending}/{run.Cancelled}/{slow.Closed && good.Closed}/{run.Tx}",run);
        await using var idle = await Run(f);
        for (int i=0;i<30;i++) idle.Advance(86400000);
        Row("长时钟","30天大步","2592000000/0/0",$"{idle.Elapsed}/{idle.Scheduled}/{idle.Tx}",idle);
        var overloaded = new Inputs(period:100);
        await using var fail = await Run(overloaded);
        Row("过载隔离","100ms周期推进1天","拒绝/False/0/True",
            $"{Rejected(() => fail.Advance(86400000))}/{fail.Active}/{fail.Scheduled}/{idle.Active}",fail);
        using var standAlone = new Simulator(f.Catalog.Virtual);
        Require(standAlone.Submit(f.Lamp.Ports[0].Id,"1.001",new(ValueKind.开关,1)));
        Row("独立模拟","停用后M14","1",standAlone.State(f.Lamp.Output(Channel.电源).Id).Number.ToString());
        var ids = new HashSet<Guid>();
        for (int i=0;i<20;i++)
        {
            await using var turn = await Run(f);
            ids.Add(turn.Run);
            Require(turn.Request(f.B,1,true));
            turn.Stop();
            Require(!turn.Active && turn.Tx == 0 && turn.Pending == 0);
        }
        Row("重复启停","20次","20",ids.Count.ToString());
        await Passive(f);
    }

    private static async Task Passive(Inputs f)
    {
        var session = new Session("只读测试",Guid.NewGuid(),Origin.Online,Mode.Link,1,Capabilities.ForSample(Mode.Link));
        var group = new MonitorBuffer(MonitorKind.Group);
        var bus = new MonitorBuffer(MonitorKind.Bus);
        group.SetRecording(true); bus.SetRecording(true);
        void Deliver(Session owner, ulong number, byte[] bytes, Knx.Core.Contracts.Direction direction = Knx.Core.Contracts.Direction.RX)
        {
            var raw = new Sample("被动输入",0,0,direction,RawFormat.cEMI,[.. bytes],"","","");
            var frame = FrameDecoder.Decode(new(owner,number,raw,Start,0,"测试",1000));
            group.Append(frame,SampleInterpretation.From(frame,false));
            bus.Append(frame,SampleInterpretation.From(frame,false));
        }
        Deliver(session,1,On());
        bool connected = true;
        var source = new PassiveSource(session,() => group.Snapshot(false));
        await using var run = await LinkageRun.StartAsync(f.Catalog,FleetMode.混合,
            new(Root.FullName,Fence,() => connected,source),start:Start);
        run.Advance(0);
        Row("启动前历史","已有1行不补录","未知",run.State(f.A).Health.ToString(),run);
        Deliver(session with { },2,On());
        Deliver(session,3,On(),Knx.Core.Contracts.Direction.TX);
        run.Advance(0);
        Row("旧会话与TX","同字段非同对象","未知",run.State(f.A).Health.ToString(),run);
        Deliver(session,4,On());
        run.Advance(0);
        var observed = run.State(f.A).Actual;
        Row("只读快照替身","RX4，捕获键，禁发","4/1/False/0",
            $"{observed?.Capture?.Sequence}/{observed?.Value?.Number}/{run.Request(f.A,0,true)}/{run.Calls}",run);
        Deliver(session,4,On(1,0));
        run.Advance(0);
        Row("重复捕获","同键不同值","1/5",$"{run.State(f.A).Actual?.Value?.Number}/{bus.Count}",run);
        Row("历史禁发","回放及独立总线","False/0/5",$"{run.Replay(group.Visible()[0])}/{run.Pending}/{bus.Count}",run);
        connected = false;
        run.Advance(0);
        Deliver(session,5,On(1,0));
        Row("断连隔离","旧实例及核心","False/6/6",$"{run.Active}/{bus.Count}/{group.Count}",run);
    }

    private static void Storage()
    {
        var f = new Inputs();
        var map = f.Catalog.Map(f.A,f.Power,Flow.实物至虚拟);
        var doc = new MappingDocument(Root.FullName);
        string file = Path.Combine(Root.FullName,"Linkage","routes.knxmap");
        Row("未加载保护","直接保存","拒绝",Rejected(() => doc.Save(f.Catalog,[map])));
        Require(doc.Open().Length == 0);
        doc.Save(f.Catalog,[map]);
        var other = new MappingDocument(Root.FullName);
        Row("映射重开","载入配置","True/False",$"{other.Open().Single() == map}/{File.ReadAllText(file).Contains("Grant")}");
        Row("未确认清空","空集合","拒绝",Rejected(() => doc.Save(f.Catalog,[])));
        foreach (var (label,invalid) in new (string,Route)[] {
            ("工程",map with { Project = map.Project with { Id = Guid.NewGuid() } }),
            ("修订",map with { Project = map.Project with { Revision = 2 } }),
            ("删除设备",map with { From = map.From with { Device = Guid.NewGuid() } }),
            ("改址",map with { From = map.From with { Address = "1.2.1" } }),
            ("对象",map with { From = map.From with { Object = "新对象" } }),
            ("DPT",map with { From = map.From with { Dpt = "5.010" } }),
            ("组变更",map with { From = map.From with { Group = "3/1/1" } }),
            ("同号新组",map with { From = map.From with { GroupId = Guid.NewGuid() } }),
            ("虚拟复制",map with { To = map.To with { Device = Guid.NewGuid() } }) })
            Row("引用"+label,"旧引用保存","拒绝",Rejected(() => doc.Save(f.Catalog,[invalid])));
        var replacement = f.Catalog.Map(f.B,f.Power,Flow.实物至虚拟);
        doc.Save(f.Catalog,[replacement]);
        Row("解除与重绑","B替代A","True", (doc.Open().Single() == replacement && map.Id != replacement.Id).ToString());
        Row("旧窗口","版本冲突","拒绝",Rejected(() => other.Save(f.Catalog,[map])));
        string data = File.ReadAllText(file);
        foreach (var (name,bad) in new[] { ("损坏","{"),("旧版",data.Replace("\"Format\":1","\"Format\":0")),
            ("夹带授权",data.Replace("\"Format\":1","\"Format\":1,\"Grant\":true")),
            ("重复键",data.Replace("\"Format\":1","\"Format\":1,\"Format\":1")) })
        {
            File.WriteAllText(file,bad);
            Row(name,"严格读取","拒绝",Rejected(() => doc.Open()));
        }
        var recovered = doc.Open(true);
        doc.Save(f.Catalog,recovered);
        Row("备份恢复","坏原件留存","True/True/1",
            $"{doc.Open().Single()==map}/{File.Exists(file+".bak")}/{Directory.GetFiles(Path.GetDirectoryName(file)!,"*.old").Length}");
        doc.Save(f.Catalog,[],true);
        Row("明确解除","删除全部并确认","0",doc.Open().Length.ToString());
    }
}
