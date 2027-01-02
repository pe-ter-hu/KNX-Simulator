using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Events;
using Knx.Linkage;
using Knx.Offline;
using Knx.Projects;
using Knx.Simulation;
using System.Globalization;
using System.Text.Json;

internal static partial class Program
{
    private static readonly DirectoryInfo Root = Directory.CreateTempSubdirectory("m15-");
    private static readonly TransactionFence Fence = new();
    private static int _count;
    private static readonly HashSet<string> Cases = [];
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static Task<LinkageRun> Run(Inputs f,FleetMode mode = FleetMode.混合,Route[]? maps = null,Func<bool>? current = null) =>
        LinkageRun.StartAsync(f.Catalog,mode,new(Root.FullName,Fence,current ?? (() => true)),maps,Start);
    private static byte[] Hex(string s) => Convert.FromHexString(s);
    private static byte[] On(int device = 1,int bit = 1,bool reply = false) =>
        Hex($"2900BCE011{device:X2}09010100{(reply ? 64 : 128)+bit:X2}");
    private static void Require(bool yes,string message = "前置失败")
    {
        if (!yes) throw new Exception(message);
    }
    private static void Row(string name,string input,string expected,string actual,LinkageRun? run = null)
    {
        Require(Cases.Add(name),"重复用例");
        string stages = run == null ? "-" : string.Join("→",run.History.TakeLast(8).Select(e => $"{e.Id.Sequence}.{e.Stage}.{e.Parent?.Sequence}"));
        Console.WriteLine($"M15|{++_count:D3}|{name}|{input}|{expected}|{actual}|{run?.Checks}|{run?.Denied}|{run?.Calls}|{run?.Claims}|{run?.Tx}|{run?.Pending}|{run?.Reason}|{stages}");
        Require(expected == actual,$"{name} 预期 {expected} 实际 {actual}");
        if (run != null)
        {
            foreach (var e in run.History.TakeLast(6))
                Console.WriteLine($"M15追踪|{_count:D3}|{e.Id.Run:N}|{e.Id.Sequence}|{e.Parent?.Sequence}|{e.Correlation:N}|{e.Source}|{e.Stage}|{e.Quality}|{e.Point?.Device:N}|{e.Point?.Object}|{e.Point?.Group}|{e.Value}|{e.Occurred:O}|{e.Received:O}|{e.Raw}|{e.Result}");
        }
    }
    private static string Rejected(Action action)
    {
        try { action(); return "误放行"; }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or JsonException or IOException)
        { return "拒绝"; }
    }
    private static async Task Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            await Separation();
            await Forwarding();
            await Protection();
            await Lighting();
            await Isolation();
            Storage();
            await Journal();
            await ExtraGuards();
            await Continuity();
            Console.WriteLine($"M15 离线与隔离专项 {_count}/{_count}，未接实物。");
        }
        finally { Root.Delete(true); }
    }

    private static async Task Separation()
    {
        var f = new Inputs();
        await using var r = await Run(f,FleetMode.实物);
        bool Rx(byte[] bytes) => r.Inject(r.Run,bytes);
        Row("身份","同名实体+虚拟","4/2/True",$"{f.Catalog.Units.Length}/{f.Catalog.Units.Count(x => x.Physical)}/{f.A.Device != f.B.Device}");
        Require(r.Request(f.Level,80,true));
        Row("入队","亮度80","80/0/True",$"{r.State(f.Level).Pending?.Value}/{r.Calls}/{r.State(f.Level).Fixture == null}",r);
        await r.FlushAsync();
        Row("发送无反馈","亮度80","1/未知/True",$"{r.Tx}/{r.State(f.Level).Health}/{r.State(f.Level).Actual == null && r.State(f.Level).Fixture == null}",r);
        var old = r.State(f.Level).Target!.Id;
        Require(Rx(Hex("2900BCE01101090202008066")));
        Row("亮度差异","目标80收到66H","80/40/True/True",$"{r.State(f.Level).Target?.Value}/{r.State(f.Level).Fixture?.Value}/{r.State(f.Level).Different}/{r.State(f.Level).Actual == null}",r);
        r.Response = new(true,"确认",true);
        Require(r.Request(f.Level,20,true));
        await r.FlushAsync();
        Row("确认独立","确认20","通信确认/40",$"{r.State(f.Level).Confirmation?.Stage}/{r.State(f.Level).Fixture?.Value}",r);
        var accepted = r.Inject(r.Run,Hex("2900BCE011010902020080CC"),responseTo:old);
        Row("旧命令迟到","旧80晚于新20","False/40/20",$"{accepted}/{r.State(f.Level).Fixture?.Value}/{r.State(f.Level).Target?.Value}",r);
        r.Response = new(false,"替身拒绝");
        Require(r.Request(f.A,0,true));
        await r.FlushAsync();
        Require(Rx(On()));
        Row("失败后独立反馈","拒发关后收到开","3/2/已拦截/1",$"{r.Calls}/{r.Tx}/{r.State(f.A).Sent?.Quality}/{r.State(f.A).Fixture?.Value?.Number}",r);
        Require(Rx(On(2)) && Rx(On(1,0)));
        Row("同组多源","A开B开A关","0/1",$"{r.State(f.A).Fixture?.Value?.Number}/{r.State(f.B).Fixture?.Value?.Number}",r);
        Require(r.Request(f.B,null,true));
        await r.FlushAsync();
        Row("组读未交付","替身拒绝","无响应",r.State(f.B).Read.ToString(),r);
        r.Response = new(true,"交付");
        Require(r.Request(f.A,null,true));
        await r.FlushAsync();
        Require(Rx(On()));
        Row("读期间被动组写","组写不结束组读","等待",r.State(f.A).Read.ToString(),r);
        Require(Rx(On(1,0,true)));
        Row("读与响应","关响应","已响应/0",$"{r.State(f.A).Read}/{r.State(f.A).Fixture?.Value?.Number}",r);
        Row("重复响应","同窗口第二条","False/重复响应",$"{Rx(On(1,1,true))}/{r.History.Last().Stage}",r);
        Require(r.Request(f.B,null,true));
        await r.FlushAsync();
        int calls = r.Calls;
        r.Advance(3000);
        await r.FlushAsync();
        Row("读超时","3000ms","超时/0",$"{r.State(f.B).Read}/{r.Calls-calls}",r);
        Row("迟到响应","超时后组响应","False/迟到响应",$"{Rx(On(2,1,true))}/{r.History.Last().Stage}",r);
        Require(r.Request(f.Level,null,true));
        await r.FlushAsync();
        Row("异常响应","8位对象收到1位","False/异常/40",$"{Rx(Hex("2900BCE011010902010041"))}/{r.State(f.Level).Read}/{r.State(f.Level).Fixture?.Value}",r);
        Require(Rx(On()));
        Row("来源乱序","前一秒的反向值","False/1",$"{r.Inject(r.Run,On(1,0),r.Now.AddSeconds(-1))}/{r.State(f.A).Fixture?.Value?.Number}",r);
        r.Advance(30000);
        Row("过期留证","30000ms","过期/1",$"{r.State(f.A).Health}/{r.State(f.A).Fixture?.Value?.Number}",r);
        r.SetOnline(f.Catalog.Points[f.A].Owner,false);
        Row("离线拦截","A离线","False/False/离线",$"{r.Request(f.A,1,true)}/{Rx(On())}/{r.State(f.A).Health}",r);
        r.SetOnline(f.Catalog.Points[f.A].Owner,true);
        Row("恢复需新反馈","A上线","未知/True/在线",$"{r.State(f.A).Health}/{Rx(On())}/{r.State(f.A).Health}",r);
        Row("DPT边界","5.010 256及小数","False/False",$"{r.Request(f.Byte,256,true)}/{r.Request(f.Byte,1.1m,true)}",r);
        Require(r.Request(f.Byte,255,true));
        await r.FlushAsync();
        Row("计数上界","5.010 255","255",r.State(f.Byte).Sent?.Value?.ToString() ?? "-",r);
        Row("实物模式","虚拟输入","False",r.Request(f.Dim,10).ToString(),r);
        var conflict = new Inputs(ambiguous:true);
        await using var other = await Run(conflict);
        Row("同源同组歧义","两对象","False/未知",$"{other.Inject(other.Run,On())}/{other.State(conflict.A).Health}",other);
    }
}
