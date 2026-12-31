using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Knx.Projects;

namespace Knx.Application;

public enum ProgramScope { 完整, 仅参数, 仅对象与关联, 只读恢复 }
public enum ProgramTrial { 正常, 领取前失败, 确认后断线, 响应超时, 回读不一致 }
public enum ProgramStage
{
    任务已创建, 预检通过, 用户已授权, 已领取执行, 已发送, 通信确认, 设备响应,
    回读验证, 最终成功, 失败, 取消, 结果未知, 等待人工恢复
}

// 目录中的设备是测试替身。GUID 只在这个隔离命名空间充当身份，不能作为物理序列号。
public sealed record ProgramTarget(Guid Project, Guid Device, string Identity, string Address,
    ProductKey Product, string OrderNumber, string Fingerprint, string Digest)
{
    public string Matrix => $"{Product.Maker} · {Product.Hardware} v{Product.HardwareVersion} · " +
        $"{Product.Product} / {OrderNumber} · {Product.Application} v{Product.Version} · {Product.Assignment}\n"+
        "本机替身  |  应用标识、参数、对象与关联清单、独立文件回读\n"+
        "USB / Tunneling / Routing / 监听 / 回放  |  不支持真实下载、擦除、重启或恢复";
}

internal sealed record ProgramImage(string Application, ImmutableArray<string> Parameters, ImmutableArray<string> Objects)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> Lines => Parameters.Concat(Objects).Prepend(Application);

    public static ProgramImage Build(DeviceDraft draft,CheckedProject project)
    {
        var sheet=draft.Sheet;
        var product=sheet.Product;
        if (draft.Suspended.Count!=0 || product.Limit!="")
            throw new InvalidDataException("含停用、类型不符的关联或受限产品。");
        var parameters=ImmutableArray.CreateBuilder<string>();
        var objects=ImmutableArray.CreateBuilder<string>();
        var visible=draft.Layout.Where(i=>i.Kind=="ParameterRefRef").Select(i=>i.Id).ToHashSet();
        foreach (var p in sheet.Parameters.Values.OrderBy(p=>p.Id,StringComparer.Ordinal))
        {
            string value=draft.Value(p.Id);
            p.Domain.Validate(value);
            if (!visible.Contains(p.Id))
            {
                if (draft.Values.ContainsKey(p.Id)) throw new InvalidDataException("隐藏参数仍有覆盖值。");
                continue;
            }
            parameters.Add($"参数 {p.Id} / {p.Definition} = {value} {p.Unit}"+(p.ReadOnly?"（只读对照）":""));
        }
        var active=draft.Layout.Where(i=>i.Kind=="ComObjectRefRef").Select(i=>i.Id).ToHashSet();
        if (draft.Overrides.Keys.Any(k=>!active.Contains(k.Id)))
            throw new InvalidDataException("关闭对象仍有标志覆盖。");
        var numbers=new HashSet<int>();
        var links=draft.Links.ToLookup(l=>l.Id);
        foreach (var id in active.Order(StringComparer.Ordinal))
        {
            var obj=sheet.Objects[id];
            if (!numbers.Add(obj.Number)) throw new InvalidDataException($"对象 {id} 编号 {obj.Number} 重复。");
            if (DeviceDraft.TypeProblem(obj.Dpt,obj.Size,Associations.Normalize(obj.Dpt)) is string problem)
                throw new InvalidDataException($"对象 {id}（{obj.Size}） · {problem}。禁止根据位宽推断类型。");
            var flags=obj.Flags.Keys.Order(StringComparer.Ordinal).Select(key=>key+"="+
                (draft.Effective(id,key) ?? throw new InvalidDataException("对象标志未知。")));
            objects.Add($"对象 {obj.Number} · {id} / {obj.Definition} · {obj.Dpt} · {obj.Size} · {string.Join(" ",flags)}");
            int order=0;
            foreach (var link in links[id])
            {
                var group=project.Get(link.Group);
                if (draft.Problem(id,group) is string error) throw new InvalidDataException(error);
                int a=project.Address(group);
                objects.Add($"关联 {id} #{++order} → {a>>11}/{a>>8&7}/{a&255} · {group.Id} · {group.Dpt} · 角色未核实");
            }
        }
        return new($"应用引用 {product.Key.Application} v{product.Key.Version} · {product.ProgramHash}",
            parameters.ToImmutable(),objects.ToImmutable());
    }

    public ProgramImage Select(ProgramImage? prior,ProgramScope scope)
    {
        if (scope==ProgramScope.完整) return this;
        if (prior==null || prior.Application!=Application) throw new InvalidOperationException("部分计划缺少同版本已核验基线。");
        if (scope==ProgramScope.仅参数 && Objects.SequenceEqual(prior.Objects)) return prior with { Parameters=Parameters };
        if (scope==ProgramScope.仅对象与关联 && Parameters.SequenceEqual(prior.Parameters)) return prior with { Objects=Objects };
        throw new InvalidOperationException("范围外也有变化，需完整预览。");
    }
}

internal sealed record ProgramState(Guid Operation, Guid Session, ProgramTarget Target, ProgramImage Image);
internal sealed record ProgramIntent(int Version,Guid Operation,Guid Session,string ProjectStamp,ProgramScope Scope,
    ProgramTrial Trial,ProgramTarget Target,ProgramState? Before,ProgramImage Expected,string PreviousSeal)
{
    public ProgramState Result => new(Operation,Session,Target,Expected);
}

internal static class ProgrammingFiles
{
    internal const int Limit=4*1024*1024;
    private static readonly JsonSerializerOptions Strict=new()
    {
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        IgnoreReadOnlyProperties=true,MaxDepth=16
    };
    internal static byte[] Encode<T>(T value)
    {
        byte[] raw=JsonSerializer.SerializeToUtf8Bytes(value,Strict);
        if(raw.Length>Limit) throw new InvalidDataException("替身清单超过 4 MiB。");
        return raw;
    }
    internal static T Decode<T>(byte[] raw) where T:class
    {
        var value=JsonSerializer.Deserialize<T>(raw,Strict);
        if (value==null || !raw.AsSpan().SequenceEqual(Encode(value)))
            throw new InvalidDataException("替身记录格式或内容损坏。");
        return value;
    }
    internal static byte[] Read(string path,int limit=Limit)
    {
        using var file=File.OpenRead(path);
        if (file.Length<=0 || file.Length>limit) throw new InvalidDataException("替身文件长度异常。");
        byte[] bytes=new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }
    internal static void WriteNew(string path,byte[] bytes)
    {
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(bytes);
        file.Flush(true);
    }
    internal static string Hash(byte[] raw)=>Convert.ToHexString(SHA256.HashData(raw));
}

public sealed class ProgrammingPlan
{
    internal ProgrammingQueue Owner { get; }
    internal DeviceDraft Draft { get; }
    internal AddressReview Review { get; }
    internal ProgramIntent Intent { get; }
    internal DateTime? PriorWrite { get; }
    internal string? PendingSeal { get; }
    internal long ContextVersion { get; }
    internal long Revision { get; }
    internal long InterfaceRevision { get; }
    internal ManagementDeadline Deadline { get; }
    internal ManagementPermit Permit { get; }=new();
    internal DateTimeOffset Created { get; }
    internal DateTimeOffset Checked { get; }
    internal DateTimeOffset Authorized { get; set; }
    public Guid TaskId { get; }
    public bool Recovery => TaskId!=Intent.Operation;
    public ProgramScope Scope=>Recovery ? ProgramScope.只读恢复 : Intent.Scope;
    public ProgramTrial Trial=>Recovery ? ProgramTrial.正常 : Intent.Trial;
    public ProgramTarget Target=>Intent.Target;
    public string Preview { get; }
    internal string History => Preview +
        $"{Created:O} · 离线 · 任务已创建\n{Checked:O} · 离线 · 预检通过\n{Authorized:O} · 离线 · 用户已授权\n";
    internal ProgrammingPlan(ProgrammingQueue owner,Guid id,DeviceDraft draft,AddressReview review,
        ProgramIntent intent,long revision,long port,ManagementDeadline deadline,DateTimeOffset created,string? pendingSeal,DateTime? priorWrite,long contextVersion)
    {
        ContextVersion=contextVersion;
        PriorWrite=priorWrite;
        PendingSeal=pendingSeal;
        Owner=owner;
        TaskId=id;
        Created=created;
        Checked=DateTimeOffset.UtcNow;
        Draft=draft;
        Review=review;
        Intent=intent;
        Revision=revision;
        InterfaceRevision=port;
        Deadline=deadline;
        var before=intent.Before?.Image.Lines.ToHashSet() ?? [];
        var after=intent.Expected.Lines.ToHashSet();
        var lines=new StringBuilder()
            .AppendLine($"仅离线 · {Scope} · {Trial} · 工程地址 {Target.Address} · {review.Device.Name}")
            .AppendLine($"任务 {id} · 会话 {owner.Session}");
        if (Recovery) lines.AppendLine($"原任务 {intent.Operation} · {intent.Scope} · {intent.Trial} · 只读核对，禁止重写");
        lines.AppendLine($"{review.Snapshot.Data.Name} r{review.Snapshot.Data.Revision} · {Target.Project}")
            .AppendLine($"{review.Snapshot.PathOf(review.Device)} · {Target.Device}")
            .AppendLine($"本机身份 {Target.Identity}").AppendLine(Target.Matrix)
            .AppendLine($"工程 {intent.ProjectStamp}\n固定指纹 {Target.Fingerprint}\n原包 {Target.Digest}")
            .AppendLine("60 秒单次许可。无实发，工程不变。发送角色未知，清单不能用于实物。中断后只读核对。")
            .AppendLine("相对上次已核验替身状态    + 新增    − 移除    = 保持");
        foreach (string line in before.Except(after)) lines.AppendLine("− "+line);
        foreach (string line in intent.Expected.Lines) lines.AppendLine((before.Contains(line)?"= ":"+ ")+line);
        Preview=lines.ToString();
    }
}
