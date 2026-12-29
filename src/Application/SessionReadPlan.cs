using Knx.Core;
using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Core.Contracts.ManagementService;

namespace Knx.Application;

public enum SessionQuery { 描述符与同线范围, 编程候选, 序列号定位, 设备与应用, 改址前核对, 改址后核对 }

public sealed class SessionReadPlan
{
    internal OnlineWorkspace Owner { get; }
    internal LinkStream Link { get; }
    internal ILinkAdapter Port { get; }
    internal ManagementProfile Profile { get; }
    internal long Generation { get; }
    internal long Lost { get; }
    internal long Errors { get; }
    internal ProductPin? Pin { get; }
    internal ManagementDeadline Deadline { get; }
    internal ushort First { get; }
    internal ushort Last { get; }
    internal ushort Local { get; }
    internal string Serial { get; }
    internal SessionQuery Query { get; }
    internal bool Loop { get; }
    internal AddressReview Review { get; }
    private int _used;
    internal bool Consume()=>Interlocked.Exchange(ref _used,1)==0;
    public string Preview { get; }

    internal SessionReadPlan(OnlineWorkspace owner,LinkStream link,ILinkAdapter port,ManagementProfile profile,
        long generation,ProductPin? pin,AddressReview review,SessionQuery query,ushort last,ushort local,string serial,bool loop)
    {
        Owner=owner; Link=link; Port=port; Profile=profile; Generation=generation; Pin=pin; Review=review;
        Query=query; Last=last; Local=local; Serial=serial; Loop=loop;
        Lost=link.Dropped; Errors=link.Protocol.Errors; Deadline=new(owner.ManagementTime);
        First=review.Snapshot.Address(review.Device);
        string scope=query switch
        {
            SessionQuery.描述符与同线范围=>$"DD0 {review.Original} ～ {Frame.Individual(last)}，共 {last-First+1} 址",
            SessionQuery.设备与应用=>"仅目标 DD0、设备属性、对象表及唯一应用的类型与版本",
            SessionQuery.编程候选=>"编程广播应答，核对原址候选",
            SessionQuery.序列号定位=>"序列广播应答，核对原址候选",
            _=>$"原址与拟用地址 {Frame.Individual(last)} 的 DD0、序列广播应答"+
                (query==SessionQuery.改址前核对?"、编程广播应答":"")
        };
        Preview=$"{(loop?"隔离协议回环，逐项串行，每步观察 100 ms":"当前会话只观察 3 秒，不发管理请求")} · {query}\n"+
            $"{review.Target}\n接口 {profile.Interface} · 会话 {link.Session.SessionId}\n"+
            $"接收地址过滤 {Frame.Individual(local)} · {scope} · 预期序列 {(serial==""?"未指定":serial)}\n"+
            "仅限授权线路，广播可能来自其他线路。60 秒一次有效。无写入、无绑定、不能证明完整性或地址空闲。";
    }
}

public sealed partial class OnlineWorkspace
{
    public SessionReadPlan PreviewRead(Guid device,SessionQuery query,string end,string local,string serial="",bool loop=false)
    {
        var snapshot=Projects.Editor.Current ?? throw new InvalidOperationException("尚无工程。");
        var pin=ProductLibrary.Open(ProductsFolder).Binding(snapshot,device);
        var review=new AddressReview(snapshot,device,pin?.Key);
        int start=review.Parse(review.Original),last=review.Parse(end),recipient=review.ParseLocal(local);
        bool address=query is SessionQuery.改址前核对 or SessionQuery.改址后核对;
        if(address) review.CheckDestination(last);
        else if(query==SessionQuery.描述符与同线范围 ? last<start : last!=start)
            throw new InvalidOperationException("范围倒置或单设备终点不符。");
        if(recipient==start || recipient==last || !address && recipient>start && recipient<last)
            throw new InvalidOperationException("目标包含接口自身。");
        serial=serial.Trim().ToUpperInvariant();
        if(address || query==SessionQuery.序列号定位 || serial!="")
        {
            if(serial.Length!=12 || !serial.All(char.IsAsciiHexDigit)) throw new InvalidDataException("序列号须为十二位十六进制。");
            ManagementCodec.CheckSerial(Convert.FromHexString(serial));
            if(query is SessionQuery.编程候选 or SessionQuery.描述符与同线范围)
                throw new InvalidOperationException("该服务不含序列号，请清空或改用序列号定位。");
        }
        ManagementService[] services=query switch
        {
            SessionQuery.描述符与同线范围=>[个体检查],
            SessionQuery.编程候选=>[编程识别],
            SessionQuery.序列号定位=>[序列定位],
            SessionQuery.设备与应用=>[个体检查,属性读取],
            SessionQuery.改址前核对=>[个体检查,编程识别,序列定位],
            SessionQuery.改址后核对=>[个体检查,序列定位],
            _=>throw new InvalidOperationException("未知查询。")
        };
        int line=snapshot.Address(review.Device)&0xff00;
        ushort filter=(ushort)(line|recipient);
        lock(_state)
        {
            if(_closing || _stream is not {} link || _adapter is not {} port ||
                Current is not {Origin:Origin.Online,Mode:Mode.Link,Capabilities:{LinkFrames:Support.Yes,
                    ExclusiveRequired:Support.No,Management:{} profile}} current ||
                !ReferenceEquals(link.Session,current) || profile.Interface!=current.InterfaceId ||
                string.IsNullOrWhiteSpace(profile.Interface) || profile.Revision==0 ||
                profile.LocalAddress!=0 && profile.LocalAddress!=filter || link.Lifetime.IsCancellationRequested)
                throw new InvalidOperationException("缺少链路上下文、接收地址不符或监听独占。");
            if(loop ? !_managementEnabled || options.Kind is not (Transport.Tunneling or Transport.Usb) ||
                port is not IManagementReadLoop test || !ReferenceEquals(test.Profile,profile) ||
                profile.Source!=ManagementSource.协议回环 || profile.LocalAddress!=filter || !services.All(profile.Supports)
                : profile.Source!=ManagementSource.未核实 || port is IManagementFixture or IManagementReadLoop)
                throw new InvalidOperationException("接口来源或逐服务能力不符，真实主动管理未开放。");
            return new(this,link,port,profile,_managementGeneration,pin,review,query,(ushort)(line|last),filter,serial,loop);
        }
    }

    private void GuardRead(SessionReadPlan plan,CancellationToken token)
    {
        plan.Deadline.Check(token);
        if(ProductLibrary.Open(ProductsFolder).Binding(plan.Review.Snapshot,plan.Review.Device.Id)!=plan.Pin)
            throw new InvalidOperationException("固定引用变化。");
        CheckReadContext(plan,token);
    }

    private void CheckReadContext(SessionReadPlan plan,CancellationToken token)
    {
        lock(_state)
        {
            if(_closing || _managementGeneration!=plan.Generation || !ReferenceEquals(_stream,plan.Link) ||
                !ReferenceEquals(_adapter,plan.Port) || !ReferenceEquals(Current,plan.Link.Session) ||
                plan.Loop && (!_managementEnabled || !ReferenceEquals(((IManagementReadLoop)plan.Port).Profile,plan.Profile)) ||
                !ReferenceEquals(Projects.Editor.Current,plan.Review.Snapshot))
                throw new InvalidOperationException("会话、工程或能力变化，请重新预览。");
        }
        if(plan.Link.Dropped!=plan.Lost || plan.Link.Protocol.Errors!=plan.Errors)
            throw new IOException("输入丢失或协议异常，无法继续核验。");
        plan.Deadline.Check(token);
    }
}
