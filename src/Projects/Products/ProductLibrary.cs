using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Knx.Projects;

public sealed class ProductChange
{
    internal ProductChange(ProductLibrary owner, ProductData next, string report, string? source = null,
        string? digest = null, CheckedProject? project = null)
        => (Owner,Next,Report,Source,Digest,Project) = (owner,next,report,source,digest,project);
    internal Guid? ManualDevice { get; init; }
    internal ProductLibrary Owner { get; }
    internal ProductData Next { get; }
    internal string? Source { get; }
    internal string? Digest { get; }
    internal CheckedProject? Project { get; }
    public string Report { get; }
    public bool Changes => !ReferenceEquals(Next,Owner.Data);
}

// 每次提交返回新快照。预览持有旧快照，提交同时检查工程上下文、库文件与来源摘要。
public sealed class ProductLibrary
{
    private readonly string _path, _stamp;
    internal ProductData Data { get; }
    public string Problem { get; }
    public ImmutableArray<ProductEntry> Entries => Data.Entries;
    public ImmutableArray<ProductPin> Pins => Data.Pins;
    private ProductLibrary(string path, string stamp, ProductData data, string problem = "")
        => (_path,_stamp,Data,Problem) = (path,stamp,data,problem);

    public static ProductLibrary Open(string folder)
    {
        string path = Path.Combine(Path.GetFullPath(folder),"products.json");
        if (!File.Exists(path)) return new(path,"",ProductData.Empty,File.Exists(path+".bak") ? "主库缺失，请恢复备份。" : "");
        var bytes = ProductStore.Bytes(path);
        string stamp = ProductStore.Stamp(bytes);
        try { return new(path,stamp,ProductStore.Decode(bytes,out _)); }
        catch (InvalidDataException ex) { return new(path,stamp,ProductData.Empty,ex.Message+" 请恢复产品备份。"); }
    }

    private void Healthy()
    {
        if (Problem != "") throw new InvalidDataException(Problem);
    }

    public void VerifySnapshot()
    {
        Healthy();
        if (_stamp=="" || ProductStore.Stamp(ProductStore.Bytes(_path))!=_stamp)
            throw new InvalidOperationException("产品库文件已变化，请重新载入。");
    }

    private ProductEntry Require(ProductEntry entry) => Entries.Any(e => ReferenceEquals(e,entry)) ? entry :
        throw new InvalidOperationException("产品选择已过期，请从当前库重新选择。");

    private ProductProgram ProgramOf(ProductEntry e) => Data.Programs.Single(p => p.Hash == e.ProgramHash);
    public ImmutableArray<StaticField> Fields(ProductEntry entry) => ProgramOf(Require(entry)).Fields;

    private string Difference(ProductEntry old, ProductEntry next, ProductProgram program)
    {
        var left = ProgramOf(old).Fields.ToDictionary(f => f.Id);
        var right = program.Fields.ToDictionary(f => f.Id);
        var changes = left.Keys.Union(right.Keys).Where(k => left.GetValueOrDefault(k) != right.GetValueOrDefault(k))
            .Select(k => $"{k}  {left.GetValueOrDefault(k)?.Attributes ?? "新增"} → {right.GetValueOrDefault(k)?.Attributes ?? "移除"}");
        return $"{old.Label} → {next.Label}，已固定 {Pins.Count(p => p.Key == old.Key)} 台。"+
            $"硬件变化 {old.HardwareHash != next.HardwareHash}，产品变化 {old.ProductHash != next.ProductHash}，映射变化 {old.PairHash != next.PairHash}，应用变化 {old.ProgramHash != next.ProgramHash}。\n"+
            string.Join("\n",changes.Take(50))+"\n对象、引用和参数差异最多列 50 项，未列结构按完整指纹核对。";
    }

    public ProductChange PreviewImport(string path, CancellationToken token = default, IProgress<int>? progress = null)
    {
        Healthy();
        var package = ProductPackage.Read(path,token,progress);
        var entries = Entries.ToBuilder();
        var programs = Data.Programs.ToDictionary(a => a.Hash);
        var report = new List<string> { $"预览 {package.Source.Source} · {package.Source.Schema} · {package.Source.Digest}",
            "仅静态资料，动态条件、参数编辑与设备编程不支持。原有绑定保持不变。" };
        report.AddRange(package.Source.Warnings);
        if (package.Entries.Length * (long)Entries.Length > 20_000_000)
            throw new InvalidDataException("批量版本比较超限，请拆分产品包。");
        var incoming = package.Programs.ToDictionary(a => a.Hash);
        int budget = 2_000_000;
        foreach (var e in package.Entries)
        {
            token.ThrowIfCancellationRequested();
            var k = e.Key;
            var program = incoming[e.ProgramHash];
            var existing = Entries.FirstOrDefault(a => a.Key == k);
            if (existing?.Fingerprint == e.Fingerprint)
            {
                report.Add((existing.Digest == e.Digest ? "同包重复 " : "异包等价 ")+e.Label);
                continue;
            }
            var collision = existing ?? Entries.FirstOrDefault(a => a.Key.Maker == k.Maker &&
                (a.Key.Application == k.Application && a.ProgramHash != e.ProgramHash ||
                 a.Key.Assignment == k.Assignment && (a.PairHash != e.PairHash || a.Key.Hardware != k.Hardware) ||
                 a.Key.Product == k.Product && (a.Key.Hardware != k.Hardware || a.ProductHash != e.ProductHash) ||
                 a.Key.Hardware == k.Hardware && a.HardwareHash != e.HardwareHash));
            if (collision != null) throw new InvalidDataException("身份或定义冲突，整包拒绝。"+Difference(collision,e,program));
            foreach (var old in Entries.Where(a => a.Key.Maker == k.Maker && a.Key.Product == k.Product))
            {
                string diff = Difference(old,e,program);
                if ((budget -= diff.Length) < 0) throw new InvalidDataException("版本差异报告超限。");
                report.Add("新增版本，保留原版本及关联。"+diff);
            }
            report.Add($"新增 {e.Label} · {e.Category} · {e.Status} {e.Limit} · 静态字段 {program.Fields.Length}");
            programs.TryAdd(e.ProgramHash,program);
            entries.Add(e);
        }
        var next = entries.Count == Entries.Length ? Data : Data with {Entries=entries.ToImmutable(),Programs=[..programs.Values]};
        next.Check();
        return new(this,next,string.Join("\n",report),Path.GetFullPath(path),package.Source.Digest);
    }

    public ProductChange PreviewRemove(ProductEntry entry)
    {
        Healthy();
        Require(entry);
        if (Pins.Any(p => p.Key == entry.Key)) throw new InvalidOperationException("已有设备固定此版本，禁止删除。");
        var rest = Entries.Remove(entry);
        return new(this,Data with {Entries=rest,Programs=Data.Programs.RemoveAll(p => !rest.Any(e => e.ProgramHash == p.Hash))},
            $"删除未绑定版本 {entry.Label}？仅检查本库登记的引用。");
    }

    private static string Links(CheckedProject project,Guid device) =>
        ProductPackage.Hash(project.Data.Links.Where(l => l.Device == device).OrderBy(l => l.Group).ThenBy(l => l.InstanceId,StringComparer.Ordinal));

    public ProductPin? Binding(CheckedProject project, Guid device)
    {
        Healthy();
        var node = project.Get(device);
        var pin = Pins.SingleOrDefault(p => p.Project == project.Data.Id && p.Device == device);
        if (pin!=null && project.Data.Configuration(device) is {} config &&
            (config.Key!=pin.Key || config.Fingerprint!=pin.Fingerprint ||
             config.Digest!=Entries.Single(e=>e.Key==pin.Key).Digest))
            throw new InvalidOperationException("工程实例和固定版本不符，原值保留待核实。");
        if (pin != null && (node.Kind != Kind.设备 || pin.Model != node.Model || pin.Links != Links(project,device)))
            throw new InvalidOperationException($"固定版本 {pin.Key} 与设备型号或已有对象关联失配，请复核。");
        if (pin != null && !project.Data.Links.Any(l=>l.Device==device) &&
            !ManualDeviceEvidence.Has(project.Data,device))
            throw new InvalidOperationException("设备来源或标识历史无法核实，原固定引用保留，暂不能确认归属。");
        return pin;
    }

    public ProductChange PreviewBind(CheckedProject project, Guid device, ProductEntry entry,
        string? proof = null, CancellationToken token = default)
    {
        Healthy();
        Require(entry);
        var node = project.Get(device);
        var k = entry.Key;
        if (node.Kind != Kind.设备 || entry.Limit != "" || node.Model != "" && node.Model != k.Product &&
            node.Model != entry.Model && node.Model != entry.OrderNumber)
            throw new InvalidDataException("设备类型、型号或产品支持范围不符。"+entry.Limit);
        var old = Pins.SingleOrDefault(p => p.Project == project.Data.Id && p.Device == device);
        var links = project.Data.Links.Where(l => l.Device == device).ToArray();
        var prior = old == null ? null : Entries.Single(e => e.Key == old.Key);
        string change = prior == null ? "首次固定" : Difference(prior,entry,ProgramOf(entry));
        if (prior != null && prior.Key != k && prior.Mapping!.Difference(entry.Mapping!) is {Length:>0} reason)
            throw new InvalidDataException($"换版不兼容，{reason}，保留原固定版本。\n"+change);
        var configuration = project.Data.Configuration(device);
        if (configuration!=null && (configuration.Key!=k || configuration.Fingerprint!=entry.Fingerprint ||
            configuration.Digest!=entry.Digest || old!=null && old.Key!=k))
            throw new InvalidDataException("已有实例参数、标志及关联，版本、定义或来源变化，禁止自动迁移。\n"+
                configuration.Describe()+"\n"+change);
        if (prior != null && prior.Key != k && (prior.Key.Maker != k.Maker || prior.Key.Product != k.Product ||
            prior.Key.Hardware != k.Hardware || links.Length != 0 || !ProgramOf(prior).Fields.SequenceEqual(ProgramOf(entry).Fields) ||
            ProgramOf(prior).Compatibility != ProgramOf(entry).Compatibility ||
            prior.Schema != entry.Schema || prior.Limit != ""))
            throw new InvalidDataException($"不兼容或现有关联可能失效，保留旧版。关联 {links.Length} 项。\n"+change);
        string? digest = null;
        if (links.Length > 0)
        {
            if (proof == null) throw new InvalidDataException("已有静态关联，需原始 .knxproj 核对内嵌定义。");
            var package = ProductPackage.Read(proof,token,embedded:true);
            digest = package.Source.Digest;
            var source = package.Source.Devices.SingleOrDefault(d => d.Id == links[0].SourceDevice);
            var embedded = package.Entries.SingleOrDefault(e => e.Key == k);
            if (digest != links[0].Digest || source?.ProductId != k.Product || source.AssignmentId != k.Assignment ||
                embedded == null || embedded.ProgramHash != entry.ProgramHash || embedded.ProductHash != entry.ProductHash ||
                embedded.HardwareHash != entry.HardwareHash || embedded.PairHash != entry.PairHash)
                throw new InvalidDataException("来源摘要、内嵌定义、硬件或应用版本冲突，保留原关联。");
            var resolved = Associations.Resolve(package.Source,null,[],token)
                .Where(b => b.DeviceId == source.Id).ToDictionary(b => b.Instance.Id);
            foreach (var l in links)
                if (!resolved.TryGetValue(l.InstanceId,out var b) || !b.Complete || b.DefinitionId != l.Definition ||
                    b.Instance.Reference != l.Object || !b.GroupIds.Contains(l.SourceGroup) || l.Application != k.Application ||
                    l.ProductId != k.Product || !ImportEvidence.Version(l.Version,out var v) || v != k.Version ||
                    l.Catalog != "" && l.Catalog != entry.Digest ||
                    Associations.Normalize(b.Dpt) != l.Type || Associations.Width(b.Size) != l.Bits)
                    throw new InvalidDataException($"对象 {l.Object} 的来源、版本或 DPT、位宽冲突。");
        }
        else if (!ManualDeviceEvidence.Has(project.Data,device))
            throw new InvalidDataException("设备缺少可核实的手建记录或静态关联，不能确认产品来源。");
        if (configuration!=null)
        {
            if (proof==null) throw new InvalidDataException("独立工程须重新提供同版原包并确认固定引用。");
            var sheet = ParameterSheet.Read(this,entry,proof,token);
            sheet.CheckStored(configuration);
            digest=entry.Digest;
        }
        var pin = new ProductPin(project.Data.Id,device,k,entry.Fingerprint,node.Model,Links(project,device));
        var next = old == pin ? Data : Data with {Pins=Pins.RemoveAll(p => p == old).Add(pin)};
        return new(this,next,$"{project.Data.Name} / {project.Label(node)} / {device}\n{change}\n固定 {k}\n定义 {entry.Fingerprint}\n核对关联 {links.Length} 项。仅登记本机产品引用，不修改工程、参数或设备。",
            digest == null ? null : Path.GetFullPath(proof!),digest,project)
            { ManualDevice = links.Length == 0 ? device : null };
    }

    public void Backup(string path, CancellationToken token = default)
    {
        Healthy();
        if (!path.EndsWith(".knxlib",StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择新的 .knxlib 文件。");
        var bytes = ProductStore.Bytes(_path);
        if (ProductStore.Stamp(bytes) != _stamp) throw new IOException("库已变化。");
        ProductStore.Atomic(path,bytes,null,token);
    }

    public ProductChange PreviewRestore(string? path = null)
    {
        path = Path.GetFullPath(path ?? _path+".bak");
        var bytes = ProductStore.Bytes(path);
        var restored = ProductStore.Decode(bytes,out bool migrate);
        var existing = Entries.ToDictionary(e => e.Key);
        foreach (var candidate in restored.Entries)
            if (existing.TryGetValue(candidate.Key,out var current) && candidate.Fingerprint != current.Fingerprint)
                throw new InvalidDataException($"恢复拒绝，{current.Label} 的同键实际定义不同。");
        if (Pins.Any(p => !restored.Pins.Contains(p))) throw new InvalidDataException("备份将丢失或改变已有固定版本，拒绝恢复。");
        var details = restored.Pins.Select(p => $"{p.Project}/{p.Device} → {p.Key} · {p.Fingerprint}");
        return new(this,restored,$"恢复 {path}，迁移目录版 {migrate}。库内版本 {Entries.Length} → {restored.Entries.Length}，固定引用 {Pins.Length} → {restored.Pins.Length}。\n"+
            (Problem == "" ? "" : "主库不可核对，恢复可能回退绑定，请检查全部备份引用。\n")+string.Join("\n",details),
            path,ProductStore.Stamp(bytes));
    }

    public ProductLibrary Commit(ProductChange draft, bool confirmed, CheckedProject? current = null,
        CancellationToken token = default)
    {
        if (!confirmed || !draft.Changes) return this;
        token.ThrowIfCancellationRequested();
        if (draft.Owner != this || draft.Project != null && !ReferenceEquals(draft.Project,current))
            throw new InvalidOperationException("产品库或工程已切换，预览失效。");
        if (draft.ManualDevice is Guid device && !ManualDeviceEvidence.Has(current!.Data,device))
            throw new InvalidOperationException("设备来源或标识历史已变化，请重新预览。");
        if (draft.Source != null)
        {
            using var input = File.OpenRead(draft.Source);
            if (input.Length > 64*1024*1024 || Convert.ToHexString(SHA256.HashData(input)) != draft.Digest)
                throw new IOException("来源已变化，请重新预览。");
        }
        ProductStore.Write(_path,draft.Next,_stamp,Problem != "",token);
        return Open(Path.GetDirectoryName(_path)!);
    }
}
