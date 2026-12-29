using System.Text.Json;
using Knx.Core.Contracts;
using Knx.Projects;

namespace Knx.Application;

public enum ManagementAction { 核对目标, 模拟改址, 只读恢复, 范围扫描 }

public sealed class ManagementPlan
{
    internal OnlineWorkspace Owner { get; }
    internal LinkStream Link { get; }
    internal IManagementFixture Adapter { get; }
    internal ManagementProfile Profile { get; }
    internal ManagementDeadline Deadline { get; }
    internal long Lost { get; }
    internal long ReplyLoss { get; }
    internal long Generation { get; }
    internal ProductPin? Pin { get; }
    private int _consumed;
    internal bool Consume() => Interlocked.Exchange(ref _consumed,1)==0;
    public Guid Operation { get; } = Guid.NewGuid();
    public AddressReview Review { get; }
    public ManagementAction Action { get; }
    public ushort Original { get; }
    public ushort Destination { get; }
    public string Identity => Profile.DeviceIdentity;
    public string Preview => $"事务模拟 · {Action} · {Operation}\n{Review.Target}\n"+
        $"接口 {Profile.Interface} · 会话 {Link.Session.SessionId} · 身份 {Identity}\n"+
        (Action==ManagementAction.范围扫描
            ? $"模拟范围 {Review.Original} ～ {Review.Line}.{Destination & 255}，逐址串行，间隔至少 65 ms。"
            : $"{Review.Original} → {Review.Line}.{Destination & 255}，仅限指定地址。")+
        "\n60 秒内有效。改址前复核编程目标及占用。中断请只读核对，不重发。工程不自动更改。";

    internal ManagementPlan(OnlineWorkspace owner,LinkStream link,IManagementFixture adapter,
        ManagementProfile profile,AddressReview review,ManagementAction action,ushort destination,
        ProductPin? pin,long generation,TimeProvider clock)
    {
        Owner=owner;
        Link=link;
        Adapter=adapter;
        Profile=profile;
        Review=review;
        Original=review.Snapshot.Address(review.Device);
        Action=action;
        Destination=destination;
        Pin=pin;
        Generation=generation;
        Lost=link.Dropped;
        ReplyLoss=link.ManagementLoss;
        Deadline=new(clock);
    }

    internal ManagementRequest Request(ManagementService service,int phase,ushort address) =>
        new(Operation,Guid.NewGuid(),Link.Session.SessionId,Review.Snapshot.Data.Id,Review.Snapshot.Data.Revision,
            Review.Device.Id,Profile.Interface,Identity,service,phase,address,Destination);
}

public sealed record ManagementResult(DiagnosticState State, string Evidence, bool Pending);

// 锁按模拟身份跨会话、跨工程生效。重启不重建许可。未决文件仅用于比对和人工核对。
internal sealed record JournalTarget(Guid Operation,Guid Session,AddressReview Review,string Identity,
    string Interface,ushort Original,ushort Destination,bool Recovery,bool Wire);

internal sealed class ManagementJournal(string root, JournalTarget plan) : IDisposable
{
    public ManagementJournal(string root,ManagementPlan plan) : this(root,new JournalTarget(plan.Operation,
        plan.Link.Session.SessionId,plan.Review,plan.Identity,plan.Profile.Interface,plan.Original,plan.Destination,
        plan.Action==ManagementAction.只读恢复,false)) { }

    private string Source=>plan.Wire ? "离线标准报文" : "事务模拟";
    private sealed record Intent(string Source,Guid Operation,Guid Session,Guid Project,long Revision,
        Guid Device,string Identity,string Interface,ushort Original,ushort Destination,DateTimeOffset Created);
    private readonly string _path = Path.Combine(root,plan.Wire ? "Transactions-Offline" : "Transactions-Sim",Convert.ToHexString(
        System.Text.Encoding.UTF8.GetBytes(plan.Identity))+".pending");
    private FileStream? _lease;
    private Intent? _record;
    public bool Pending => File.Exists(_path);

    public void Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _lease = new FileStream(_path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if (plan.Recovery)
        {
            if (!Pending || new FileInfo(_path).Length > 8192)
                throw new InvalidDataException("找不到可核对的模拟意图。");
            var previous = JsonSerializer.Deserialize<Intent>(File.ReadAllBytes(_path));
            if (previous == null || previous.Source != Source || previous.Operation == Guid.Empty ||
                previous.Session == Guid.Empty || previous.Project != plan.Review.Snapshot.Data.Id ||
                previous.Device != plan.Review.Device.Id || previous.Revision != plan.Review.Snapshot.Data.Revision ||
                previous.Identity != plan.Identity || previous.Interface != plan.Interface ||
                previous.Original != plan.Original || previous.Destination != plan.Destination)
                throw new InvalidDataException("未决意图与目标不符，保留证据。");
            _record=previous;
        }
        else if (Pending) throw new InvalidOperationException("存在未决意图，请先人工只读恢复。");
    }

    public void Prepare()
    {
        var intent = new Intent(Source,plan.Operation,plan.Session,plan.Review.Snapshot.Data.Id,
            plan.Review.Snapshot.Data.Revision,plan.Review.Device.Id,plan.Identity,plan.Interface,
            plan.Original,plan.Destination,DateTimeOffset.UtcNow);
        using var file = new FileStream(_path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(file,intent);
        file.Flush(true);
        _record=intent;
    }

    public void Verify()
    {
        if (_record==null || !Pending || new FileInfo(_path).Length>8192 ||
            JsonSerializer.Deserialize<Intent>(File.ReadAllBytes(_path))!=_record)
            throw new InvalidDataException("意图损坏或已变化，停止交付。");
    }

    public void Archive(string outcome,string evidence)
    {
        Verify();
        string name = _path+"."+_record!.Operation.ToString("N")+"."+outcome;
        using (var file = new FileStream(name+"."+plan.Operation.ToString("N")+".txt",
            FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(evidence));
            file.Flush(true);
        }
        File.Move(_path,name);
    }

    public void Dispose() => _lease?.Dispose();
}
