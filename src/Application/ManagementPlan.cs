using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Knx.Core.Contracts;
using Knx.Projects;

namespace Knx.Application;

public enum ManagementAction { 核对目标, 模拟改址, 只读恢复, 范围扫描 }

internal sealed class ManagementPermit
{
    private int _consumed;
    public bool Consume() => Interlocked.Exchange(ref _consumed,1)==0;
}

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
    private readonly ManagementPermit _permit=new();
    internal bool Consume() => _permit.Consume();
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
    string Interface,ushort Original,ushort Destination,bool Recovery,bool Wire,bool Programming=false)
{
    public bool WithEvidence=>Wire || Programming;
}

// 仅离线事务使用。保留原始前置记录，恢复时按相同的格式和上下文重新解码。
internal sealed record WireBaseline(int Version, Guid Operation, OfflineLineImage Before, byte Tx, byte Rx, string Request);

internal sealed partial class ManagementJournal(string root, JournalTarget plan) : IDisposable
{
    public ManagementJournal(string root,ManagementPlan plan) : this(root,new JournalTarget(plan.Operation,
        plan.Link.Session.SessionId,plan.Review,plan.Identity,plan.Profile.Interface,plan.Original,plan.Destination,
        plan.Action==ManagementAction.只读恢复,false)) { }

    private string Source=>plan.Programming ? "离线编程替身" : plan.Wire ? "离线标准报文" : "事务模拟";
    private sealed record Intent(string Source,Guid Operation,Guid Session,Guid Project,long Revision,
        Guid Device,string Identity,string Interface,ushort Original,ushort Destination,DateTimeOffset Created,
        [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? EvidenceHash=null,
        [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] ReadingHead? Readings=null);
    private readonly string _path = Path.Combine(root,plan.Programming ? "Programming-Sim" : plan.Wire ? "Transactions-Offline" : "Transactions-Sim",Convert.ToHexString(
        System.Text.Encoding.UTF8.GetBytes(plan.Identity))+".pending");
    private FileStream? _lease;
    private Intent? _record;
    private bool _orphaned;
    public bool Pending => _orphaned || (plan.WithEvidence && _record!=null) || File.Exists(_path);
    private string Prefix(Intent intent) => _path+"."+intent.Operation.ToString("N");
    private static void Save(string path,byte[] data)
    {
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.Write(data);
        stream.Flush(true);
    }

    // 摘要检测截断、错配与意外损坏，不提供来源认证。
    private static string Digest(Intent intent,byte[] data)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(intent with {EvidenceHash=null}));
        hash.AppendData(data);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private Guid OriginalOperation => _record?.Operation ?? throw new InvalidOperationException("没有原始意图。");
    private byte[] ReadEvidence()
    {
        if (!plan.WithEvidence || _record?.EvidenceHash==null)
            throw new InvalidDataException("旧版未决缺少前置清单，禁止自动结案，请人工核查。");
        string path=Prefix(_record)+".before.json";
        var file=new FileInfo(path);
        if(!file.Exists || file.Length<=0 || file.Length>(plan.Programming ? ProgrammingFiles.Limit : 3000000))
            throw new InvalidDataException("原始前置证据缺失或超限。");
        var raw=File.ReadAllBytes(path);
        if(Digest(_record,raw)!=_record.EvidenceHash)
            throw new InvalidDataException("前置清单或意图已损坏，须人工核查。");
        return raw;
    }

    public WireBaseline ReadBaseline()
    {
        if (!plan.Wire) throw new InvalidOperationException();
        var raw=ReadEvidence();
        var baseline=JsonSerializer.Deserialize<WireBaseline>(raw);
        if (baseline is not {Version:1,Before:not null} || baseline.Operation!=OriginalOperation ||
            !raw.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(baseline)))
            throw new InvalidDataException("离线清单版本或结构不兼容。");
        return baseline;
    }

    private (string Path,byte[] Bytes)? _observation;

    private void VerifyObservation()
    {
        if(_observation is not {} copy || !File.Exists(copy.Path) ||
            new FileInfo(copy.Path).Length!=copy.Bytes.Length ||
            !File.ReadAllBytes(copy.Path).AsSpan().SequenceEqual(copy.Bytes))
            throw new InvalidDataException("本次回读原始证据缺失或变化，保留未决。");
    }

    public void Observe(OfflineLineImage image)
    {
        if(!plan.Wire || _record==null) throw new InvalidOperationException("无离线意图。");
        if(image.SerialResponses.Length>200000 || image.AdditionalResponses.Length>200000)
            throw new InvalidDataException("回读记录超限，保留原意图。");
        var path=Prefix(_record)+"."+plan.Operation.ToString("N")+".after.json";
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {Version=1,_record.Operation,Attempt=plan.Operation,
            _record.EvidenceHash,Created=DateTimeOffset.UtcNow,After=image});
        SaveObservation(path,bytes);
    }

    private void SaveObservation(string path,byte[] bytes)
    {
        Save(path,bytes);
        _observation=(path,bytes);
        VerifyObservation();
    }

    public void Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _lease = new FileStream(_path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if(plan.Programming) CheckOrphans();
        if(plan.WithEvidence && !Pending)
        {
            // 未决索引丢失但仍有原始清单时，不能把它视为新事务。
            const string suffix=".before.json";
            foreach(string path in Directory.EnumerateFiles(Path.GetDirectoryName(_path)!,Path.GetFileName(_path)+".*"+suffix))
            {
                string prefix=path[..^suffix.Length];
                if(File.Exists(prefix+".verified") || File.Exists(prefix+".not-sent")) continue;
                _orphaned=true;
                throw new InvalidDataException("发现未归档清单但缺少未决索引，请人工核查。");
            }
        }
        if (plan.Recovery)
        {
            if (!Pending || new FileInfo(_path).Length > 8192)
                throw new InvalidDataException("找不到可核对的未决意图。");
            var previous = JsonSerializer.Deserialize<Intent>(File.ReadAllBytes(_path));
            if (previous == null || previous.Source != Source || previous.Operation == Guid.Empty ||
                previous.Session == Guid.Empty || previous.Project != plan.Review.Snapshot.Data.Id ||
                previous.Device != plan.Review.Device.Id || previous.Revision != plan.Review.Snapshot.Data.Revision ||
                previous.Identity != plan.Identity || previous.Interface != plan.Interface ||
                previous.Original != plan.Original || previous.Destination != plan.Destination)
                throw new InvalidDataException("未决意图与目标不符，保留证据。");
            _record=previous;
            if(plan.WithEvidence) Verify();
        }
        else if (Pending) throw new InvalidOperationException("存在未决意图，请先人工只读恢复。");
    }

    public void Prepare(WireBaseline? baseline=null)
    {
        if (plan.Programming) throw new InvalidOperationException();
        PrepareEvidence(baseline==null ? null : JsonSerializer.SerializeToUtf8Bytes(baseline));
    }

    private void PrepareEvidence(byte[]? baseline)
    {
        if(plan.WithEvidence!=(baseline!=null) || plan.Recovery)
            throw new InvalidOperationException("操作来源或意图类型不符。");
        var intent = new Intent(Source,plan.Operation,plan.Session,plan.Review.Snapshot.Data.Id,
            plan.Review.Snapshot.Data.Revision,plan.Review.Device.Id,plan.Identity,plan.Interface,
            plan.Original,plan.Destination,DateTimeOffset.UtcNow);
        if(baseline!=null)
        {
            if (plan.Programming) intent=intent with {Readings=new(0,ProgrammingFiles.Hash(baseline))};
            intent=intent with {EvidenceHash=Digest(intent,baseline)};
            string file=Prefix(intent)+".before.json";
            try { Save(file,baseline); }
            finally { _orphaned=File.Exists(file); }
        }
        Save(_path,JsonSerializer.SerializeToUtf8Bytes(intent));
        _orphaned=false;
        _record=intent;
    }

    public void Verify()
    {
        if(plan.WithEvidence && _record!=null && !File.Exists(_path)) _orphaned=true;
        if (_record==null || !File.Exists(_path) || new FileInfo(_path).Length>8192)
            throw new InvalidDataException("意图缺失或超限，停止交付。");
        var bytes=File.ReadAllBytes(_path);
        if(JsonSerializer.Deserialize<Intent>(bytes)!=_record ||
            (plan.WithEvidence && !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(_record))))
            throw new InvalidDataException("意图损坏或已变化，停止交付。");
        if(plan.Programming) ReadProgram();
        else if(plan.Wire) ReadBaseline();
    }

    public void Archive(string outcome,string evidence,Action? beforeCommit=null,
        Action<string,string>? commitProgramming=null)
    {
        Verify();
        if(plan.WithEvidence && outcome=="verified") VerifyObservation();
        string name = _path+"."+_record!.Operation.ToString("N")+"."+outcome;
        // 先保存证据，只有未决索引成功改名才表示结案。证据名不预告成功。
        string report=plan.WithEvidence ? Prefix(_record)+".review" : name;
        using (var file = new FileStream(report+"."+plan.Operation.ToString("N")+".txt",
            FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(evidence));
            file.Flush(true);
        }
        beforeCommit?.Invoke();
        if(plan.WithEvidence) Verify();
        if(plan.WithEvidence && outcome=="verified") VerifyObservation();
        if (plan.Programming && outcome=="verified")
        {
            if (commitProgramming==null) throw new InvalidOperationException("缺少最终编程上下文核验。");
            commitProgramming(_path,name);
        }
        else File.Move(_path,name);
        if(plan.WithEvidence) _record=null;
    }

    public void Dispose() => _lease?.Dispose();
}
