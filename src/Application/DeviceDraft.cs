using System.Collections.Immutable;
using Knx.Core;
using Knx.Projects;

namespace Knx.Application;

// 仅内存预览。每次修改生成新草稿，撤销或取消可直接返回原快照。
public sealed class DeviceDraft
{
    private readonly CheckedProject _project;
    private readonly ProductLibrary _library;
    private readonly ProductPin _pin;
    private readonly ImmutableHashSet<string> _visible, _active;
    public Guid Device => _pin.Device;
    public Guid Project => _pin.Project;
    public ParameterSheet Sheet { get; }
    public ImmutableArray<LayoutItem> Layout { get; }
    public ImmutableDictionary<string,string> Values { get; }
    public ImmutableDictionary<(string Id,string Flag),bool> Overrides { get; }
    public ImmutableArray<(string Id,Guid Group)> Links { get; }
    public ImmutableHashSet<(string Id,Guid Group)> Suspended { get; }
    private readonly string _package;
    internal string PackagePath=>_package;
    internal void VerifyCurrent(CheckedProject? current)
    {
        Verify(current,_library);
        _library.VerifySnapshot();
        using var input = File.OpenRead(_package);
        if (input.Length>64*1024*1024 || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=Sheet.Product.Digest)
            throw new InvalidDataException("原包已变化，草稿失效。");
    }

    internal DeviceConfiguration Snapshot()
    {
        var order = new Dictionary<string,int>();
        return new(Device,_pin.Key,_pin.Fingerprint,Sheet.Product.Digest,
            [.. Values.OrderBy(p=>p.Key,StringComparer.Ordinal)
                .Select(p=>new ParameterOverride(p.Key,Sheet.Parameters[p.Key].Definition,p.Value))],
            [.. Overrides.OrderBy(p=>p.Key.Id,StringComparer.Ordinal).ThenBy(p=>p.Key.Flag,StringComparer.Ordinal)
                .Select(p=>new FlagOverride(p.Key.Id,Sheet.Objects[p.Key.Id].Definition,p.Key.Flag,p.Value))],
            [.. Links.Select(l=>new GroupAssociation(l.Id,Sheet.Objects[l.Id].Definition,l.Group,_project.Get(l.Group).Dpt,
                Sheet.Objects[l.Id].Bits!.Value,order[l.Id]=order.GetValueOrDefault(l.Id)+1,
                "未核实","手工",Suspended.Contains(l)))]);
    }

    public string Change { get; }
    internal string Impact()
    {
        var before = _project.Data.Configuration(Device);
        var original = before?.Parameters.ToImmutableDictionary(p=>p.Reference,p=>p.Raw) ??
            ImmutableDictionary<string,string>.Empty;
        var oldLayout = Sheet.Evaluate(original);
        var lines = new List<string> { Change, $"设备 {_project.Label(_project.Get(Device))} · {Sheet.Product.Label}" };
        foreach (var p in Sheet.Parameters.Values)
        {
            string previous = original.GetValueOrDefault(p.Id,p.Default);
            if (Value(p.Id)!=previous) lines.Add($"{p.Text} [{p.Id}] {previous} → {Value(p.Id)} {p.Unit}");
        }
        void Show(LayoutItem item,string operation)
        {
            string path=string.Join(" › ",item.Path.Select(b=>b.Title));
            string details=item.Kind=="ComObjectRefRef" && Sheet.Objects.TryGetValue(item.Id,out var o)
                ? $" · {o.Function} · DPT {o.Dpt} / {o.Size}" : "";
            lines.Add($"{operation} {path} · {item.Id}{details}");
        }
        foreach (var item in oldLayout.Except(Layout)) Show(item,"关闭");
        foreach (var item in Layout.Except(oldLayout)) Show(item,"启用");
        var oldFlags = before?.Flags.ToDictionary(f=>(f.Reference,f.Flag),f=>f.Enabled) ?? [];
        foreach (var (id,flag) in Overrides.Keys.Union(oldFlags.Keys))
        {
            var old=oldFlags.TryGetValue((id,flag),out bool enabled) ? enabled?"Enabled":"Disabled" :
                Sheet.Objects[id].Flags[flag].InheritedValue;
            if (old!=Effective(id,flag)) lines.Add($"{id} · {flag} {old} → {Effective(id,flag)}");
        }
        var priorLinks=before?.Associations.Select(a=>(Id:a.Reference,Group:a.Group)).ToHashSet() ?? [];
        foreach (var l in priorLinks.Except(Links)) lines.Add($"解除 {l.Id} → {_project.Label(_project.Get(l.Group))}");
        foreach (var l in Links.Except(priorLinks)) lines.Add($"新增 {l.Id} → {_project.Label(_project.Get(l.Group))}");
        foreach (var l in Suspended) lines.Add($"保留停用 {l.Id} → {_project.Label(_project.Get(l.Group))} · 请解除并重新核对");
        return string.Join("\n",lines);
    }

    public static DeviceDraft Open(CheckedProject project, Node device, ProductLibrary library,
        string package, CancellationToken token = default)
    {
        if (device.Kind != Kind.设备 || !ReferenceEquals(device,project.Get(device.Id)))
            throw new InvalidOperationException("请选择当前工程设备。");
        library.VerifySnapshot();
        var pin = library.Binding(project,device.Id) ?? throw new InvalidOperationException("设备未固定产品版本。");
        if (project.Data.Links.Any(l=>l.Device == device.Id))
            throw new InvalidOperationException("已有导入证据，需核对原工程实例覆盖。暂不允许按产品默认值生成草稿。");
        var product = library.Entries.Single(e=>e.Key==pin.Key && e.Fingerprint==pin.Fingerprint);
        var sheet = ParameterSheet.Read(library,product,package,token);
        var c = project.Data.Configuration(device.Id);
        if (c!=null) sheet.CheckStored(c);
        var result = new DeviceDraft(project,library,pin,sheet,
            c?.Parameters.ToImmutableDictionary(p=>p.Reference,p=>p.Raw) ?? ImmutableDictionary<string,string>.Empty,
            c?.Flags.ToImmutableDictionary(f=>(f.Reference,f.Flag),f=>f.Enabled) ?? ImmutableDictionary<(string,string),bool>.Empty,
            c==null ? [] : [..c.Associations.Select(a=>(a.Reference,a.Group))],
            c==null ? "按产品默认值预览" : "已按同版原包核对配置",null,Path.GetFullPath(package));
        result.VerifyCurrent(project);
        return result;
    }

    public void Verify(CheckedProject? current, ProductLibrary library)
    {
        if (!ReferenceEquals(current,_project) || !ReferenceEquals(_library,library) ||
            library.Binding(_project,Device) != _pin)
            throw new InvalidOperationException("工程、产品库或设备来源已变化，请重新预览。");
    }

    private DeviceDraft(CheckedProject project, ProductLibrary library, ProductPin pin, ParameterSheet sheet,
        ImmutableDictionary<string,string> values, ImmutableDictionary<(string,string),bool> flags,
        ImmutableArray<(string Id,Guid Group)> links, string reason, DeviceDraft? prior, string? package=null)
    {
        (_project,_library,_pin,Sheet,Values,Overrides,Links) = (project,library,pin,sheet,values,flags,links);
        _package = prior?._package ?? package!;
        Layout = sheet.Evaluate(values);
        _visible = Layout.Where(i=>i.Kind=="ParameterRefRef").Select(i=>i.Id).ToImmutableHashSet();
        _active = Layout.Where(i=>i.Kind=="ComObjectRefRef").Select(i=>i.Id).ToImmutableHashSet();
        var retained = prior?.Suspended ?? project.Data.Configuration(Device)?.Associations
            .Where(a=>a.Suspended).Select(a=>(a.Reference,a.Group)).ToImmutableHashSet() ?? [];
        Suspended = links.Where(l=>retained.Contains(l) || Problem(l.Id,project.Get(l.Group))!=null).ToImmutableHashSet();
        var report = new List<string> { reason };
        if (prior != null)
        {
            foreach (var item in prior.Layout.Except(Layout)) report.Add($"隐藏 {item.Kind} {item.Id}");
            foreach (var item in Layout.Except(prior.Layout)) report.Add($"显示 {item.Kind} {item.Id}");
            foreach (var link in links)
            {
                string? issue = Problem(link.Id,project.Get(link.Group));
                if (issue != null) report.Add($"保留失效关联 {link.Id} → {link.Group}，{issue}");
                else if (Suspended.Contains(link))
                    report.Add($"关联需复核 {link.Id} → {link.Group}");
            }
        }
        Change = string.Join("\n",report);
    }

    public string Value(string id) => Values.GetValueOrDefault(id,Sheet.Parameters[id].Default);
    public DeviceDraft Set(string id,string? raw)
    {
        if (!_visible.Contains(id) || Sheet.Parameters[id].ReadOnly)
            throw new InvalidOperationException("参数隐藏、只读或不存在。");
        var value = raw ?? Sheet.Parameters[id].Default;
        Sheet.Parameters[id].Domain.Validate(value);
        var next = value==Sheet.Parameters[id].Default ? Values.Remove(id) : Values.SetItem(id,value);
        return new(_project,_library,_pin,Sheet,next,Overrides,Links,$"{id} {Value(id)} → {value}",this);
    }

    public DeviceDraft ResetValues() => new(_project,_library,_pin,Sheet,Values.Clear(),Overrides,Links,
        "恢复全部参数（含隐藏项）\n"+string.Join("\n",Values.OrderBy(p=>p.Key,StringComparer.Ordinal)
            .Select(p=>$"{p.Key} {p.Value} → {Sheet.Parameters[p.Key].Default}")),this);

    public string? Effective(string id,string flag) => Overrides.TryGetValue((id,flag),out bool value)
        ? (value ? "Enabled" : "Disabled") : Sheet.Objects[id].Flags[flag].InheritedValue;

    public DeviceDraft Flag(string id,string flag,bool? enabled)
    {
        if (!_active.Contains(id) || !Sheet.Objects[id].Flags.TryGetValue(flag,out var original) ||
            original.Locked || original.InheritedValue == null)
            throw new InvalidOperationException("对象关闭、标志锁定或缺少声明。");
        var next = enabled.HasValue ? Overrides.SetItem((id,flag),enabled.Value) : Overrides.Remove((id,flag));
        var text = enabled.HasValue ? enabled.Value ? "Enabled" : "Disabled" : $"继承 {original.InheritedValue}";
        return new(_project,_library,_pin,Sheet,Values,next,Links,$"{id} {flag} {Effective(id,flag)} → {text}",this);
    }

    // 仅比较工程声明，不解码、不发送，也不依据顺序推断发送角色。
    public static string? TypeProblem(string raw,string size,string groupType)
    {
        var bits = Associations.Width(size);
        if (bits is null or <= 0 || size.Length == 0 || !char.IsAsciiDigit(size[0])) return "对象长度无效";
        if (size!=size.Trim() || size.Contains("  ") || size.Any(char.IsControl) ||
            size.Split(' ')[0].Any(ch=>!char.IsAsciiDigit(ch))) return "对象长度声明异常";
        string type = Associations.Normalize(raw);
        if (GroupDpt.Bits(type) is not int expected) return $"DPT 缺失、多候选或未支持 [{raw}]";
        if (expected != bits) return "DPT 与位宽冲突";
        return type == groupType ? null : $"组地址类型不匹配 {type} / {groupType}";
    }

    public string? Problem(string id, Node group)
    {
        if (group.Kind!=Kind.组地址 || !ReferenceEquals(_project.Get(group.Id),group)) return "组地址不属于当前工程快照";
        if (!_active.Contains(id)) return "对象未启用";
        var obj = Sheet.Objects[id];
        if (Effective(id,"CommunicationFlag")!="Enabled") return "通信标志未启用或不明";
        return TypeProblem(obj.Dpt,obj.Size,group.Dpt);
    }

    public DeviceDraft Associate(string id, Node group, bool add)
    {
        if (group.Kind!=Kind.组地址 || !ReferenceEquals(_project.Get(group.Id),group))
            throw new InvalidOperationException("请选择当前工程组地址。");
        var edge = (id,group.Id);
        if (Links.Contains(edge)==add) throw new InvalidOperationException("关联重复或不存在。");
        if (add && Problem(id,group) is string problem) throw new InvalidOperationException(problem);
        if (add && Links.Length >= 10000) throw new InvalidOperationException("草稿关联数量超限。");
        return new(_project,_library,_pin,Sheet,Values,Overrides,add ? Links.Add(edge) : Links.Remove(edge),
            $"{(add ? "关联" : "解除")} {id} → {_project.Label(group)} [{group.Id}]，发送角色未核实",this);
    }
}
