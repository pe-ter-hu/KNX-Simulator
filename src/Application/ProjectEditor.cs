using System.Collections.Immutable;
using Knx.Diagnostics;
using Knx.Projects;

namespace Knx.Application;

public sealed class ProjectDraft
{
    internal ProjectDraft(CheckedProject before, CheckedProject after, string description, bool undo)
        => (Before, After, Description, IsUndo) = (before, after, description, undo);
    internal CheckedProject Before { get; }
    internal CheckedProject After { get; }
    internal bool IsUndo { get; }
    internal DeviceDraft? ConfigurationDraft { get; set; }
    public Guid AddedDevice { get; internal set; }
    internal Guid RemovedDevice { get; set; }
    public string Description { get; }
}

// 单一编辑会话。调用方串行提交，草稿绑定原快照，索引发布沿用在线分发边界。
public sealed partial class ProjectEditor
{
    private readonly ProjectSession _session;
    internal ProjectEditor(ProjectSession session) => _session = session;
    private readonly List<(Engineering Data, ImmutableHashSet<Guid> Origins)> _history = [];
    private string? _stamp;
    internal string? SavedStamp => _stamp;
    public string? FileName { get; private set; }
    public bool Dirty { get; private set; }
    public CheckedProject? Current { get; private set; }
    public string SourceName => _session.Source.Project?.Name ?? "未载入";
    private CheckedProject Active => Current ?? throw new InvalidOperationException("请先打开或新建工程。");
    private Engineering Data => Active.Data;

    private static GroupIndex BuildIndex(CheckedProject p)
    {
        var data = p.Data;
        var refs = data.Links.ToLookup(l => l.Group);
        var sources = data.Nodes.Where(n => n.Kind == Kind.设备).ToDictionary(p.Address, n => n.Name);
        var groups = data.Nodes.Where(n => n.Kind == Kind.组地址).ToArray();
        var details = new Dictionary<ushort, GroupDetail>();
        foreach (var n in groups)
        {
            ushort address = p.Address(n);
            var links = refs[n.Id];
            var summary = string.Join("、", links.Take(4).Select(l => $"{p.Label(p.Get(l.Device))}/{l.Object}"));
            if (summary.Length > 480) summary = summary[..(char.IsHighSurrogate(summary[479]) ? 479 : 480)] + "…";
            if (links.Count() > 4) summary += $" 等 {links.Count()} 项";
            details.Add(address, new(summary, links.Any() ? "工程与 M6 静态对象" : "工程组地址", "",
                $"{address >> 11}/{address >> 8 & 7}/{address & 255}"));
        }
        return new($"{data.Id:N} · r{data.Revision}", sources, groups.ToDictionary(p.Address, n => n.Name),
            groups.ToDictionary(p.Address, n => n.Dpt), data.Name, details);
    }

    // 换工程、重开及撤销均构成新的编辑上下文，即使 ID 和内容与过去完全相同。
    private static Engineering Rebind(Engineering data) =>
        data with { Nodes = [.. data.Nodes.Select(n => n.BindCopy())] };

    private Node RequireCurrent(Node candidate)
    {
        var current = Active.Get(candidate.Id);
        if (!candidate.IsEditOf(current))
            throw new InvalidOperationException("对象来源不符或版本已过期，请从当前工程重新选择。");
        return current;
    }

    private void Reset(Engineering? data, string? path, string? stamp, bool dirty)
    {
        var next = data == null ? null : new CheckedProject(Rebind(data));
        SwitchProject(next, next == null ? null : BuildIndex(next), path, stamp, dirty);
    }

    // 导入也从这里接管已校验的快照。格式只跟随当前工程，预览、取消和失败不切换。
    private void SwitchProject(CheckedProject? next, GroupIndex? index, string? path, string? stamp,
        bool dirty, bool imported = false)
    {
        using var change=_session.ChangingContext();
        _session.SwitchEditor(index);
        _v3 = next?.Data.Configurations != null;
        Current = next;
        FileName = path;
        _stamp = stamp;
        Dirty = dirty;
        _history.Clear();
        ResetOrigins(path == null ? null : next?.Data, imported: imported);
        _importContext = new();
    }

    private void Guard(bool discard)
    {
        if (Dirty && !discard) throw new InvalidOperationException("工程尚未保存，已取消切换。");
    }

    public void Create(string name, bool discard = false)
    {
        Guard(discard);
        Reset(Engineering.New(name), null, null, true);
    }

    public void Close(bool discard = false)
    {
        Guard(discard);
        Reset(null, null, null, false);
    }

    public void Open(string file, bool discard = false, bool recover = false)
    {
        Guard(discard);
        var path = Path.GetFullPath(file);
        if (!path.EndsWith(recover ? ".bak" : ".knxwork", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择对应类型的工程或备份。");
        var stored = ProjectStore.Read(path);
        Reset(recover ? stored.Data with { Id = Guid.NewGuid() } : stored.Data,
            recover ? null : path, recover ? null : stored.Stamp, recover || stored.Migrated);
        if (recover) ResetOrigins(stored.Data,recover:true);
    }

    private bool _v3;
    public bool NeedsUpgrade => !_v3 && Current?.Data.Configurations!=null;
    public string UpgradePreview => $"升级 v2 → v3 · {Data.Name} · r{Data.Revision}\n"+
        $"原件 {FileName} · 摘要 {_stamp}\n保全原件、凭据、适用清单及备份至 {FileName}.v2-archive。"+
        "旧程序无法打开 v3，不能无损降级。确认升级并保存？";
    public void Save(string? newFile = null, bool confirmUpgrade = false)
    {
        if (NeedsUpgrade && (!confirmUpgrade || newFile!=null))
            throw new InvalidOperationException("请在原文件确认升级并保存后再另存。");
        using var change=_session.ChangingContext();
        if (newFile == null)
        {
            _stamp = ProjectStore.Save(FileName ?? throw new InvalidOperationException("请指定新文件。"), Data, _stamp, confirmUpgrade);
            _v3 = Data.Configurations!=null;
            SaveOrigins(Data);
            Dirty = false;
            return;
        }
        var path = Path.GetFullPath(newFile);
        bool copy = FileName != null;
        var next = copy ? Data with { Id = Guid.NewGuid() } : Data;
        string stamp = ProjectStore.Save(path, next, null);
        SaveOrigins(next);
        if (copy) Reset(next, path, stamp, false);
        else { FileName = path; _stamp = stamp; Dirty = false; }
    }

    private ProjectDraft Preview(Engineering next, string operation, bool undo = false)
    {
        var before = Active;
        if (_v3 && next.Configurations==null) next = next with {Configurations=new([])};
        var after = new CheckedProject(next with { Revision = checked(Data.Revision + 1) });
        var lines = new List<string>();
        if (next.Name != Data.Name || next.Notes != Data.Notes)
            lines.Add($"{Data.Name} {Data.Notes} → {next.Name} {next.Notes}");
        var remaining = next.Nodes.ToDictionary(n => n.Id);
        foreach (var n in Data.Nodes)
        {
            if (!remaining.Remove(n.Id, out var updated)) lines.Add("删除 " + before.Label(n));
            else if (n != updated || before.Label(n) != after.Label(updated))
                lines.Add($"{before.Label(n)} → {after.Label(updated)}");
        }
        foreach (var n in remaining.Values) lines.Add("新增 " + after.Label(n));
        static string Describe(CheckedProject p, SourceLink l) =>
            $"{p.Label(p.Get(l.Device))}/{l.Object} → {p.Label(p.Get(l.Group))} · {l.SourceDevice}/{l.SourceGroup}";
        foreach (var l in Data.Links.Except(next.Links)) lines.Add("解除 " + Describe(before, l));
        foreach (var l in next.Links.Except(Data.Links)) lines.Add("映射 " + Describe(after, l));
        if (next.Configurations!=Data.Configurations)
        {
            var old = Data.Devices.ToDictionary(c=>c.Device);
            foreach (var c in next.Devices)
            {
                if (old.Remove(c.Device,out var previous))
                {
                    if (previous==c) continue;
                    lines.Add("原配置 "+previous.Describe());
                }
                lines.Add("新配置 "+c.Describe());
            }
            foreach (var c in old.Values) lines.Add("移除配置 "+c.Describe());
            if (Data.Configurations==null && next.Configurations!=null)
                lines.Add("首次正式保存前须确认格式升级至 v3。");
        }
        if (lines.Count == 0) throw new InvalidOperationException("没有变化。");
        return new(before, after, $"{operation} · {lines.Count} 项\n" + string.Join("\n", lines), undo);
    }

    public ProjectDraft Configure(DeviceDraft draft)
    {
        draft.VerifyCurrent(Current);
        var next = draft.Snapshot();
        var previous = Data.Configuration(draft.Device);
        if (previous!=null && previous.Parameters.SequenceEqual(next.Parameters) &&
            previous.Flags.SequenceEqual(next.Flags) && previous.Associations.SequenceEqual(next.Associations))
            throw new InvalidOperationException("没有变化。");
        var items = Data.Devices.RemoveAll(c=>c.Device==draft.Device).Add(next);
        var preview = Preview(Data with {Configurations=new(items)},"实例配置 · "+draft.Impact());
        preview.ConfigurationDraft = draft;
        return preview;
    }

    public ProjectDraft ClearConfiguration(DeviceDraft draft)
    {
        draft.VerifyCurrent(Current);
        if (Data.Configuration(draft.Device)==null) throw new InvalidOperationException("没有可清除的实例配置。");
        var items = Data.Devices.RemoveAll(c=>c.Device==draft.Device);
        var preview = Preview(Data with {Configurations=new(items)},"清除配置及手工关联");
        preview.ConfigurationDraft = draft;
        return preview;
    }

    public ProjectDraft Info(string name, string notes) => Preview(Data with { Name = name, Notes = notes }, "工程信息");
    // 历史不完整时仍可编辑工程，但新设备的 ID 必须由编辑器生成。
    public ProjectDraft AddNewDevice(Node template)
    {
        if (template.Kind != Kind.设备 || template.IsBound)
            throw new InvalidOperationException("请选择独立的新设备。");
        return PrepareAdd(template with { Id = Guid.NewGuid() });
    }

    public ProjectDraft Add(Node node)
    {
        if (node.Kind == Kind.设备 && !_knownHistory)
            throw new InvalidOperationException(Incomplete);
        return PrepareAdd(node);
    }

    private ProjectDraft PrepareAdd(Node node)
    {
        if (node.IsBound) throw new InvalidOperationException("新增须使用独立的新对象。");
        if (node.Kind == Kind.设备 && _used.Contains(node.Id))
            throw new InvalidOperationException("该设备标识已使用，请使用新标识或撤销删除。");
        var draft = Preview(Data with { Nodes = Data.Nodes.Add(node.BindCopy()) }, "新增");
        if (node.Kind == Kind.设备) draft.AddedDevice = node.Id;
        return draft;
    }
    public ProjectDraft Edit(Node node)
    {
        var old = RequireCurrent(node);
        if (old.Kind != node.Kind) throw new InvalidDataException("不能改变对象种类。");
        bool replace = old.Model != node.Model;
        if (replace && (Data.Configuration(node.Id)!=null || Data.Links.Any(l => l.Device == node.Id)))
            throw new InvalidDataException("无法证明新型号兼容。请核对并先解除来源关联。" + Active.References(node.Id));
        return Preview(Data with { Nodes = Data.Nodes.Replace(old, node.BindCopy()) },
            (replace ? "替换型号，保留实例 ID 和位置引用" : "编辑") + " · " + Active.References(node.Id));
    }

    public ProjectDraft Delete(Node node)
    {
        var n = RequireCurrent(node);
        Guid id = n.Id;
        if (Data.Nodes.Any(x => x.Parent == id || x.Location == id) ||
            Data.Links.Any(l => l.Device == id || l.Group == id))
            throw new InvalidDataException("请先移动子项或解除关联。" + Active.References(id));
        var next = Data with { Nodes = Data.Nodes.Remove(n) };
        if (Data.Configuration(id)!=null) next=next with {Configurations=new(Data.Devices.RemoveAll(c=>c.Device==id))};
        var draft = Preview(next, "删除");
        if (n.Kind == Kind.设备) draft.RemovedDevice = n.Id;
        return draft;
    }

    public ProjectDraft Detach(Node node)
    {
        var device = RequireCurrent(node);
        return Preview(Data with { Links = Data.Links.RemoveAll(l => l.Device == device.Id) },
            "解除该设备的全部静态来源关联");
    }

    // 只核对用户选择的一台设备，绝不自动创建或转换 ETS 工程对象。
    public ProjectDraft Match(Node node)
    {
        var source = _session.Source;
        var file = source.Project ?? throw new InvalidOperationException("请在新建或打开工程前加载 M6 只读来源。");
        var n = RequireCurrent(node);
        Guid id = n.Id;
        if (n.Kind != Kind.设备 || Data.Links.Any(l => l.Device == id))
            throw new InvalidDataException("请选择未映射的设备。");
        var devices = file.Devices.Where(d => d.Address == Active.Address(n)).ToArray();
        if (devices.Length != 1 || devices[0].ProductId != n.Model || n.Model == "")
            throw new InvalidDataException("需要唯一同址来源设备，型号须等于来源 ProductRefId。");
        var device = devices[0];
        var groups = Data.Nodes.Where(g => g.Kind == Kind.组地址).ToDictionary(Active.Address);
        var original = file.Groups.ToDictionary(g => g.Id);
        var links = Data.Links.ToBuilder();
        foreach (var obj in source.Objects.Where(o => o.DeviceId == device.Id && o.Instance.Links.Length > 0))
        {
            if (!obj.Complete || obj.Instance.Links.Length != obj.GroupIds.Length)
                throw new InvalidDataException("来源关联不完整或冲突。");
            foreach (string key in obj.GroupIds)
            {
                var g = original[key];
                if (!groups.TryGetValue(g.Address, out var target) || source.Index?.Detail(g.Address)?.Problem != "" ||
                    source.Index.Candidates(g.Address) != target.Dpt)
                    throw new InvalidDataException($"请核对来源组址 {g.Display(file.Style)}、冲突和 DPT。");
                string version = file.Programs.GetValueOrDefault(obj.Application)?.Version ??
                    source.Catalog?.Programs.GetValueOrDefault(obj.Application)?.Version ?? "";
                links.Add(new(id, target.Id, file.Digest, source.Catalog?.Digest ?? "", device.Id, key,
                    device.ProductId, obj.Instance.Id, obj.Instance.Reference, obj.Application, version, obj.DefinitionId, Associations.Normalize(obj.Dpt),
                    Associations.Width(obj.Size) ?? 0));
            }
        }
        return Preview(Data with { Links = links.ToImmutable() }, $"核对只读来源 {file.Name} · {file.Digest[..16]} · {device.Name}");
    }

    public ProjectDraft Undo() => _history.Count == 0 ? throw new InvalidOperationException("没有可撤销的操作。") :
        Preview(Rebind(_history[^1].Data), "撤销上次变更", true);

    public void Apply(ProjectDraft draft, bool confirmed)
    {
        if (!confirmed) return;
        // 首次升级保存不会替换 Current，但保存前预览的撤销可能仍指向 v2。
        if (!ReferenceEquals(Current, draft.Before) || (_v3 && draft.After.Data.Configurations == null))
            throw new InvalidOperationException("草稿已过期，请重新预览。");
        draft.ConfigurationDraft?.VerifyCurrent(Current);
        var index = BuildIndex(draft.After);
        using var change=_session.ChangingContext();
        _session.SwitchEditor(index);
        if (draft.IsUndo)
        {
            _manual = _history[^1].Origins;
            _history.RemoveAt(_history.Count - 1);
        }
        else
        {
            if (_history.Count == 32) _history.RemoveAt(0);
            _history.Add((Data,_manual));
            if (draft.AddedDevice != Guid.Empty)
            {
                _used.Add(draft.AddedDevice);
                _manual = _manual.Add(draft.AddedDevice);
            }
            if (draft.RemovedDevice != Guid.Empty) _manual = _manual.Remove(draft.RemovedDevice);
        }
        Current = draft.After;
        Dirty = true;
    }
}
