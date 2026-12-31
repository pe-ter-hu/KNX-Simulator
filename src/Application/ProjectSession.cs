using System.Collections.Immutable;
using Knx.Core;
using Knx.Diagnostics;
using Knx.Projects;

namespace Knx.Application;

public sealed record ProjectSnapshot(EtsFile? Project, EtsFile? Catalog, ImmutableArray<Binding> Objects,
    GroupIndex? Index, ImmutableArray<string> Warnings);

public sealed class ProjectSession
{
    private readonly Lock _gate = new();
    private long _generation;
    private volatile ProjectSnapshot _current = new(null, null, [], null, []);
    private OnlineWorkspace? _online;
    private CancellationTokenSource? _pending;
    public ProjectSnapshot Current => _current;

    public ProjectEditor Editor { get { lock (_gate) return field ??= new(this); } }
    private ProjectSnapshot? _readOnly;
    internal ProjectSnapshot Source { get { lock (_gate) return _readOnly ?? _current; } }

    internal void SwitchEditor(GroupIndex? index)
    {
        lock (_gate)
        {
            Cancel();
            if (index == null)
            {
                if (_readOnly != null) Publish(_readOnly);
                _readOnly = null;
            }
            else
            {
                var source = _readOnly ?? _current;
                Publish(new(null, null, [], index, []));
                _readOnly = source;
            }
        }
    }

    private void RequireReadOnly()
    {
        if (_readOnly != null) throw new InvalidOperationException("请先关闭可编辑工程。");
    }

    // 仅供断开在线链路的隔离演练。复用会话切换版本，短租约不跨越整个等待队列。
    // 只记录编辑器与离线会话的变化。调用方在不持有会话锁时完成实际编辑、保存和通知。
    private long _contextVersion;
    private int _changes;
    internal long ProgrammingVersion
    {
        get { lock (_gate) return _changes==0 ? _contextVersion : throw new InvalidOperationException("工程或会话正在变化。"); }
    }

    internal IDisposable ChangingContext()
    {
        lock (_gate)
        {
            ++_contextVersion;
            ++_changes;
            return new Change(this);
        }
    }

    private sealed class Change(ProjectSession owner) : IDisposable
    {
        public void Dispose() { lock (owner._gate) --owner._changes; }
    }

    // 只允许受检的本机索引移名。不可在锁内执行时钟、UI、Trace、用户回调或遍历历史。
    internal void CommitProgramming(ProgrammingPlan plan,CancellationToken token,string pending,string verified,
        ManagementDeadline.Sample sample)
    {
        lock (_gate)
        {
            var snapshot=plan.Review.Snapshot;
            if (!_programming || _changes!=0 || _contextVersion!=plan.ContextVersion ||
                _online!=null || _interfaceRevision!=plan.InterfaceRevision ||
                !ReferenceEquals(Editor.Current,snapshot) || Editor.Dirty || Editor.SavedStamp!=plan.Intent.ProjectStamp ||
                plan.Authorized==default)
                throw new InvalidOperationException("归档前工程、授权或会话变化，保留未决。");
            sample.Verify();
            plan.Deadline.CheckSystemTime(token);
            token.ThrowIfCancellationRequested();
            File.Move(pending,verified,overwrite:false);
        }
    }

    private bool _programming;
    private long _interfaceRevision;
    internal long OfflineRevision
    {
        get { lock (_gate) return _online==null ? _interfaceRevision : throw new InvalidOperationException("请先断开在线接口。"); }
    }
    internal void ClaimProgramming(long revision)
    {
        lock (_gate)
        {
            if (_programming || OfflineRevision!=revision) throw new InvalidOperationException("编程忙或会话变化。");
            _programming=true;
        }
    }
    internal void ReleaseProgramming() { lock (_gate) _programming=false; }

    internal void Attach(OnlineWorkspace online)
    {
        lock (_gate)
        {
            if (_online != null) throw new InvalidOperationException("一个工程上下文只能同时绑定一个在线工作区。");
            if (_programming) throw new InvalidOperationException("离线编程事务尚未结束。");
            ++_interfaceRevision;
            _online = online;
        }
    }
    internal void Detach(OnlineWorkspace online) { lock (_gate) if (_online == online) _online = null; }

    public void Cancel()
    {
        lock (_gate)
        {
            ++_generation;
            _pending?.Cancel();
            _pending = null;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            RequireReadOnly();
            Cancel();
            Publish(new(null, null, [], null, []));
        }
    }

    private void Publish(ProjectSnapshot next, CancellationToken token = default)
    {
        if (_online == null) _current = next;
        else _online.ChangeIndex(() =>
        {
            token.ThrowIfCancellationRequested();
            _current = next;
        });
    }

    public Task<bool> LoadAsync(string path, CancellationToken token = default, IProgress<int>? progress = null)
    {
        long ticket;
        ProjectSnapshot previous;
        CancellationTokenSource job;
        lock (_gate)
        {
            RequireReadOnly();
            Cancel();
            job = _pending = CancellationTokenSource.CreateLinkedTokenSource(token);
            previous = _current;
            ticket = _generation;
        }
        return Task.Run(() =>
        {
            try
            {
                job.Token.ThrowIfCancellationRequested();
                var file = EtsFile.Read(path, job.Token, progress);
                var next = Build(file.IsProject ? file : previous.Project, file.IsProject ? previous.Catalog : file,
                    ticket, job.Token);
                progress?.Report(100);
                lock (_gate)
                {
                    if (ticket != _generation) return false;
                    job.Token.ThrowIfCancellationRequested();
                    Publish(next, job.Token);
                    return true;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
            finally
            {
                lock (_gate) if (_pending == job) _pending = null;
                job.Dispose();
            }
        });
    }

    private static ProjectSnapshot Build(EtsFile? project, EtsFile? catalog, long revision, CancellationToken token)
    {
        var warnings = new List<string>();
        if (catalog != null) warnings.AddRange(catalog.Warnings);
        if (project == null) return new(null, catalog, [], null, [.. warnings]);
        warnings.AddRange(project.Warnings);
        var objects = Associations.Resolve(project, catalog, warnings, token);
        var links = objects.SelectMany(o => o.GroupIds.Select(id => (id, o))).ToLookup(p => p.id, p => p.o);
        var sources = new Dictionary<ushort, string>();
        var targets = new Dictionary<ushort, string>();
        var candidates = new Dictionary<ushort, string>();
        var details = new Dictionary<ushort, GroupDetail>();
        foreach (var devices in project.Devices.Where(d => d.Address.HasValue).GroupBy(d => d.Address!.Value))
        {
            if (devices.Count() != 1) warnings.Add($"物理地址冲突 {devices.Key}。");
            else if (devices.First().Name != "") sources.Add(devices.Key, devices.First().Name);
        }
        foreach (var groups in project.Groups.GroupBy(g => g.Address))
        {
            token.ThrowIfCancellationRequested();
            var g = groups.First();
            bool duplicate = groups.Count() != 1;
            if (!duplicate && g.Name != "") targets.Add(g.Address, g.Name);
            var bound = groups.SelectMany(x => links[x.Id]).ToArray();
            var evidence = groups.Select(x => (From: "组地址", Raw: x.Dpt))
                .Concat(bound.Select(o => (From: o.Evidence, Raw: o.Dpt))).Where(x => x.Raw != "").ToArray();
            var types = evidence.SelectMany(x => x.Raw.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Distinct().Select(Associations.Normalize).Distinct().Order().Take(17).ToArray();
            string? conflict = bound.FirstOrDefault(o => o.Conflict != "")?.Conflict;
            string reason = duplicate ? "组地址冲突" : types.Length > 16 ? "DPT候选超限" :
                conflict != null ? conflict : types.Length > 1 ? "DPT冲突" : bound.Any(o => !o.Complete) && g.Dpt == "" ? "对象引用证据不足" :
                types.Length == 1 && GroupDpt.Bits(types[0]) is int bits &&
                bound.Any(o => o.Size != "" && Associations.Width(o.Size) != bits) ? "对象位宽不符" : "";
            string dpts = string.Join("+", types);
            if (dpts.Length > 512) { reason = "DPT候选超限"; dpts = ""; }
            candidates.Add(g.Address, dpts);
            if (reason != "") warnings.Add($"{g.Display(project.Style)} {reason}。");
            string summary = string.Join("、", bound.Take(4).Select(o => $"{o.DeviceId}/{o.Instance.Reference} {o.Text}"));
            if (summary.Length > 480) summary = summary[..(char.IsHighSurrogate(summary[479]) ? 479 : 480)] + "…";
            if (bound.Length > 4) summary += $" 等 {bound.Length} 项";
            details.Add(g.Address, new(summary, string.Join("、", evidence.Select(e => e.From).Distinct()),
                reason, g.Display(project.Style)));
        }
        string version = $"{project.ProjectId} · {project.Digest[..16]} · {catalog?.Digest[..16] ?? "内嵌"} · {revision}";
        var index = new GroupIndex(version, sources, targets, candidates, project.Name, details);
        return new(project, catalog, objects, index, [.. warnings]);
    }
}
