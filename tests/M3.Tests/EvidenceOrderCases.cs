using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using static Knx.Application.DiagnosticState;
using static Knx.Application.SessionQuery;

namespace M3.Tests;

internal static partial class Program
{
    // 本文件与第六轮业务源码兼容。保留每例的原始输入、实际领取数量和最终状态。
    private static async Task<bool> EvidenceOrderCases(bool overlap=false)
    {
        const string serial="AABBCC112233",dd="2900B060110111FE0303400701",
            program="2900B0E011010000010140",locate="2900B0E0110100000B03DDAABBCC11223312030000";
        static string Prop(string key,string value)=>$"2900B060110111FE{5+value.Length/2:X2}03D6"+key+value;
        static string Size(int n)=>Prop("00471000",n.ToString("X4"));
        static string Page(int start,int count)=>Prop($"0047{count:X1}{start:X3}",
            string.Concat(Enumerable.Range(start,count).Select(i=>i==1?"0000":i==3?"0003":"0001")));
        string[] normal=[dd,Prop("000B1001",serial),Prop("000C1001","AABB"),
            Prop("000F1001","0102030405060708090A"),Prop("00361001","01"),Size(3),
            Page(1,3),Prop("02011001","0003"),Prop("020D1001","AABB000114")];
        string[] other=[dd[..^1]+"2",normal[1][..^1]+"4",normal[2][..^1]+"C",normal[3][..^1]+"B",
            normal[4][..^1]+"0",Size(4),normal[6][..^1]+"4",normal[7][..^1]+"4",normal[8][..^1]+"5"];
        string[] labels=["DD0","PID11","PID12","PID15","PID54","计数","分页","类型","版本"];
        static string Next(string raw)=>raw.Replace("1101","1102");
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var clock=new BoundaryClock();
            var adapter=new BinaryPort(Transport.Tunneling);
            await using var w=new OnlineWorkspace(new Factory(()=>adapter),new(Transport.Tunneling,"隔离演算"))
                {ManagementFolder=temp.FullName,ManagementTime=clock};
            var device=SetupRead(w);
            w.Connect(); await Ready(w); await Until(()=>adapter.Stream!=null);
            w.EnableManagementSimulation(true);
            bool all=true;
            foreach(string part in overlap?new[]{"F07"}:new[]{"F05","F06","占用"})
            {
                int total=0,passed=0;
                async Task Case(string name,int stop,Func<int,string,string[]> change,
                    DiagnosticState state=请求被拒绝,SessionQuery query=设备与应用,int size=3,string? conflict=null,
                    PageCheck? page=null)
                {
                    var plan=w.PreviewRead(device,query,query is 设备与应用 or 编程候选 or 序列号定位?"1.1.1":"1.1.2",
                        "1.1.254",query is 描述符与同线范围 or 编程候选?"":serial,true);
                    int before=adapter.Sent.Count;
                    var injected=new List<string>();
                    adapter.Respond=q=>
                    {
                        int i=adapter.Sent.Count-before;
                        string answer=q.Code switch
                        {
                            ManagementCode.描述读=>q.Destination==0x1101?dd:Next(dd),
                            ManagementCode.编程地址读=>program,
                            ManagementCode.序列地址读=>locate,
                            _=>q.Property switch
                            {
                                {Pid:71,Start:0}=>Size(size),
                                {Pid:71} slot=>Page(slot.Start,slot.Count),
                                {Pid:1}=>normal[7], {Pid:13}=>normal[8],
                                _=>normal[i-1]
                            }
                        };
                        var rows=change(i,answer);
                        injected.AddRange(rows.Select(raw=>$"{i}={raw}"));
                        return rows;
                    };
                    var result=await w.ExecuteReadAsync(plan,true);
                    int actual=adapter.Sent.Count-before;
                    bool version=result.Evidence.Contains("版本 20（1.4）");
                    bool rawOk=conflict==null || result.Evidence.Contains(conflict,StringComparison.Ordinal);
                    bool ok=result.State==state && actual==stop && rawOk && !result.Pending && w.Tx==0 &&
                        (state==已响应 || !version);
                    if(page!=null)
                    {
                        ok&=page.Verify(name,result.State,actual,result.Evidence,w.Tx,ok);
                        adapter.Before=null;
                        clock.Next=null;
                    }
                    total++;
                    if(ok) passed++;
                    if(page==null) Console.WriteLine($"{part}|{name}|{result.State}|{actual}|{version}|{rawOk}|{ok}|{string.Join(',',injected)}");
                    if(!ok) Console.WriteLine("判定差异 "+result.Evidence.Split('\n',StringSplitOptions.RemoveEmptyEntries).Last());
                }

                if(part=="F07")
                {
                    // 沿用原 Case 的真实领取和编码路径，预期页独立于被测解码器。
                    static string Slice(int start,int length,int changed=0)=>Prop($"0047{length:X1}{start:X3}",
                        string.Concat(Enumerable.Range(start,length).Select(i=>i==changed?"0004":i==1?"0000":i==3?"0003":"0001")));
                    static string Original(int n,int pos)
                    {
                        int start=1+5*((pos-1)/5);
                        return Page(start,Math.Min(5,n-start+1));
                    }
                    Task Overlap(string name,int size,int at,int start,int length,int pos,bool early=false)
                    {
                        string bad=Slice(start,length,pos);
                        return Case(name,at,(i,r)=>i!=at?[r]:early?[bad,r]:[r,bad],size:size,
                            page:new(Original(size,pos),bad,pos,7+(pos-1)/5,at));
                    }
                    foreach(int at in new[]{7,8,9})
                    foreach(int start in new[]{2,3})
                        await Overlap($"覆盖{start}@{at}",3,at,start,1,start);

                    await Overlap("单项表首对象",1,7,1,1,1);
                    await Overlap("同起点缩短先于类型",5,8,1,3,3,true);
                    await Overlap("完整页在版本之前",5,9,1,5,5,true);
                    await Overlap("页内多元素",6,9,2,3,3);
                    await Overlap("跨页覆盖前页尾",6,10,4,3,5);
                    await Overlap("跨页覆盖后页首",6,10,4,3,6,true);
                    await Overlap("末页包含于迟到页",6,9,2,5,6);
                    await Overlap("接收第三页时反证首页",13,9,3,2,4,true);
                    await Overlap("中间页跨界迟到",63,20,29,5,32,true);
                    await Overlap("非满末页最后一项",63,21,62,2,63);
                    await Overlap("最大表末项",64,21,64,1,64);
                    await Overlap("末页后反证首项",64,20,1,2,1);
                    await Overlap("当前页与先来短页矛盾",3,7,2,1,2,true);

                    Task Good(string name,int size,int at,params string[] extra)
                    {
                        int stop=6+(size+4)/5+2;
                        return Case(name,stop,(i,r)=>i==at?[..extra,r]:[r],已响应,size:size,
                            page:new(Page(1,Math.Min(size,5)),Version:true));
                    }
                    await Good("同值缩短和同值跨页",6,9,Page(1,2),Page(4,3));
                    await Good("无关来源与接收者",3,9,Next(Slice(2,1,2)),Slice(2,1,2).Replace("11FE","11FD"));
                    await Good("其他对象及无关属性",3,8,Prop("01471002","0004"),Prop("00481002","0004"));
                    await Good("编号指示不属无连接窗口",3,8,Slice(3,1,3).Replace("03D6","43D6"));
                    await Good("计数前未来页不参加比较",3,4,Slice(2,1,2));
                    await Case("重复不能替代缺失类型",8,(i,r)=>i==8?[Page(2,1)]:[r],已响应,page:new(Page(1,3)));
                    await Case("提前末页不能补缺",8,(i,r)=>i==5?[Page(6,1),r]:i==8?[]:[r],size:6,page:new(Page(1,5)));
                    await Case("跨页未请求元素不得补页",8,(i,r)=>i==8?[Page(4,3)]:[r],size:6,page:new(Page(1,5),Page(4,3)));
                    await Case("计数晚变",8,(i,r)=>i==8?[r,Size(2)]:[r],page:new(Size(3),Size(2)));
                    foreach(var (label,raw) in new[]{
                        ("末项之外",Page(4,1)),("部分越界",Page(3,2)),("属性拒绝",Prop("00470002","00")),
                        ("宽度错误",Prop("00471002","01")),("长度不整除",Prop("00472002","000100")),
                        ("异常范围",Prop("00472FFF","00010003"))})
                        await Case(label,8,(i,r)=>i==8?[r,raw]:[r],page:new(Page(1,3),raw));

                    string reverse=Slice(2,1,2);
                    void Deliver()=>adapter.Stream.Deliver(Direction.RX,RawFormat.cEMI,Hex(reverse),0,reverse.Length/2);
                    int baseline=adapter.Sent.Count;
                    adapter.Before=()=>{if(adapter.Sent.Count==baseline+7) Deliver();};
                    await Case("类型领取前排空",7,(_,r)=>[r],page:new(Page(1,3),reverse,2,7,8));
                    // 回环返回后首次检查期限发生在窗口切换后。注入发生在同一线程，不依赖睡眠。
                    foreach(int at in new[]{8,9})
                        await Case(at==8?"版本领取前窗口交界":"最终排空反证",at,(i,r)=>
                        {
                            if(i==at) clock.Next=Deliver;
                            return [r];
                        },page:new(Page(1,3),reverse,2,7,9));
                    await Case("反证后相同原页不恢复",8,(i,r)=>i==8?[reverse,Page(1,3),r]:[r],
                        page:new(Page(1,3),reverse,2,7,8));
                    var previous=adapter;
                    adapter=new BinaryPort(Transport.Tunneling);
                    previous.Stop.SetException(new IOException("切换测试会话"));
                    await Until(()=>adapter.Stream!=null && ReferenceEquals(w.Current,adapter.Stream.Session));
                    Check(w.Current!.SessionId!=previous.Stream.Session.SessionId && previous.Stream.Lifetime.IsCancellationRequested);
                    w.EnableManagementSimulation(true);
                    await Case("重连旧流迟到隔离",9,(i,r)=>
                    {
                        if(i==8) previous.Stream.Deliver(Direction.RX,RawFormat.cEMI,Hex(reverse),0,reverse.Length/2);
                        return [r];
                    },已响应,page:new(Page(1,3),Version:true));
                }
                else if(part=="F05")
                {
                    for(int k=0;k<normal.Length;k++)
                    {
                        foreach(int at in new[]{k+1,k+2,9}.Where(n=>n<=9).Distinct())
                        {
                            await Case($"{labels[k]}冲突@{at}",at,(i,r)=>i==at?[r,other[k]]:[r],conflict:other[k]);
                            await Case($"{labels[k]}重复@{at}",9,(i,r)=>i==at?[normal[k],r]:[r],已响应);
                        }
                    }
                    await Case("迟到身份先到",3,(i,r)=>i==3?[other[1],r]:[r],conflict:other[1]);
                    await Case("迟到身份不能替代厂家",3,(i,r)=>i==3?[other[1]]:[r],conflict:other[1]);
                    await Case("无关设备与收件人",9,(i,r)=>i==3?[Next(other[1]),other[1].Replace("11FE","11FD"),r]:[r],已响应);
                    await Case("未请求的未来版本",9,(i,r)=>i==2?[other[8],r]:[r],已响应);
                    await Case("错身份立即停",2,(i,r)=>i==2?[other[1]]:[r],conflict:other[1]);
                    await Case("缺少指定身份",2,(i,r)=>i==2?[]:[r]);
                    await Case("跨址迟到",2,(i,r)=>i==2?[other[0],r]:[r],请求被拒绝,描述符与同线范围,conflict:other[0]);
                    await Case("跨址重复",2,(i,r)=>i==2?[dd,r]:[r],已响应,描述符与同线范围);
                    await Case("编程跨步骤异址",4,(i,r)=>i switch{2=>[],4=>[r,program.Replace("1101","1103")],_=>[r]},
                        请求被拒绝,改址前核对,conflict:program.Replace("1101","1103"));
                    await Case("编程跨步骤同值",4,(i,r)=>i switch{2=>[],4=>[program,r],_=>[r]},状态未知,改址前核对);
                    await Case("编程多候选",1,(_,r)=>[r,Next(r)],请求被拒绝,编程候选);
                    await Case("序列冲突",1,(_,r)=>[r,r.Replace("2233","2234")],请求被拒绝,序列号定位);
                    await Case("序列同值",1,(_,r)=>[r,r],已响应,序列号定位);
                }
                else if(part=="F06")
                {
                    foreach(var (a,b) in new[]{(3,64),(64,3),(1,3),(3,1),(0,3),(3,65)})
                        await Case($"计数{a}再{b}",6,(i,r)=>i==6?[Size(a),Size(b)]:[r],conflict:Size(b));
                    foreach(int n in new[]{0,1,3,5,6,63,64,65})
                    {
                        bool valid=n is >=1 and <=64;
                        int steps=valid?6+(n+4)/5+(n>=3?2:0):6;
                        await Case($"边界{n}",steps,(i,r)=>i==6?[r,r]:[r],valid?已响应:请求被拒绝,size:n);
                    }
                    foreach(string bad in new[]{Prop("00471000","03"),Prop("00471000","00000003"),
                        Prop("00470000",""),Prop("00472000","00030003")})
                        await Case("计数异常"+bad[22..],6,(i,r)=>i==6?[r,bad]:[r]);
                    await Case("缺第一页",7,(i,r)=>i==7?[]:[r],size:6);
                    await Case("缺第二页",8,(i,r)=>i==8?[]:[r],size:6);
                    await Case("第一页错位",7,(i,r)=>i==7?[Page(2,5)]:[r],size:6);
                    await Case("页宽错误",7,(i,r)=>i==7?[Prop("00473001","000103")]:[r]);
                    await Case("首页设备类型非法",7,(i,r)=>i==7?[r.Replace("30010000","30010001")]:[r]);
                    await Case("重复首页",10,(i,r)=>i==8?[Page(1,5),r]:[r],已响应,size:6);
                    await Case("末页越界",8,(i,r)=>i==8?[Page(6,2)]:[r],size:6);
                    await Case("部分重叠",8,(i,r)=>i==8?[Page(5,2),r]:[r],size:6);
                    await Case("分页跨步矛盾",8,(i,r)=>i==8?[Page(1,5)[..^1]+"2",r]:[r],size:6);
                    await Case("晚到计数",7,(i,r)=>i==7?[Size(4),r]:[r],size:6);
                    await Case("类型错误",8,(i,r)=>i==8?[other[7]]:[r]);
                    await Case("类型长度错误",8,(i,r)=>i==8?[Prop("02011001","03")]:[r]);
                    await Case("权限或属性拒绝",2,(i,r)=>i==2?[Prop("000B0001","00")]:[r]);
                }
                else
                {
                    string peer=Next(dd).Replace("11FE","1109");
                    await Case("异目的新址",1,(i,r)=>i==1?[r,peer]:[],请求被拒绝,改址前核对,conflict:peer);
                    await Case("异目的旧址",1,(i,r)=>i==1?[dd.Replace("11FE","1109")]:[],请求被拒绝,改址后核对);
                    foreach(var raw in new[]{peer.Replace("1102","1202"),peer.Replace("1102","11FE"),peer[..^2],"2E"+peer[2..]})
                        await Case("无关"+raw,4,(i,r)=>i==1?[raw]:[],状态未知,改址前核对);
                    await Case("静默",3,(_,_)=>[],状态未知,改址后核对);
                }
                Console.WriteLine($"M12-{part} 同例 {passed}/{total}");
                all&=passed==total;
            }
            return all;
        }
        finally {temp.Delete(true);}
    }
}
