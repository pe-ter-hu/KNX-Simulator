using System.Collections.Immutable;
using Knx.Events;
using Knx.Projects;

namespace Knx.ViewModels;

public sealed record ReadOnlyContext(ProjectView? Project, Func<bool> IsCurrent);

public sealed partial class ShellViewModel
{
    // 仅在界面线程取值。传递组地址投影和快照失效判断，不暴露编辑器、工作区和发送入口。
    public ReadOnlyContext ReadContext()
    {
        if (_closed || Manager.Busy || Loading) throw new InvalidOperationException("工程不可用或加载中。");
        var source = Projects.Current;
        var active = Projects.Editor.Current;
        ProjectView? view = null;
        if (active != null)
        {
            var groups = active.Data.Nodes.Where(n => n.Kind == Knx.Projects.Kind.组地址).ToImmutableDictionary(n => n.Id, n =>
            {
                var ga = active.Address(n);
                return new GroupReference(n.Id, $"{ga >> 11}/{ga >> 8 & 7}/{ga & 255}", n.Dpt);
            });
            view = new(new(active.Data.Id, active.Data.Revision), groups);
        }
        return new(view, () => !_closed && !Manager.Busy && !Loading &&
            ReferenceEquals(Projects.Current, source) && ReferenceEquals(Projects.Editor.Current, active));
    }
}

public sealed partial class MonitorViewModel
{
    private GroupEvents? _events;
    public GroupEvents? Events => IsGroup ? _events ??= new() : null;
}

// 与捕获缓冲独立。只接收当前运行的递增事件，拒绝旧实例、重复及附带捕获的模拟输入。
public sealed class GroupEvents : Bindable
{
    private const int Capacity = 10000;
    private readonly Queue<BusinessEvent> _history = [];
    private EventStream.Reader? _reader;
    public long Overwritten { get; private set; }
    public long Rejected { get; private set; }
    public int Count => _history.Count;
    public bool Visible => Count > 0 || _reader != null;
    public string Header => $"虚拟设备事件  ·  留存 {Count}  覆盖 {Overwritten}  拒绝 {Rejected}  ·  无物理捕获或确认";
    public BusinessEvent[] Rows { get; private set; } = [];
    public string Filter { get => field; set { if (Set(ref field, value)) Refresh(); } } = "";
    public bool Frozen { get => field; set { if (Set(ref field, value) && !value) Refresh(); } }
    public ActionCommand Clear { get; }

    public GroupEvents()
    {
        Clear = new(() =>
        {
            _history.Clear();
            Rows = [];
            Overwritten = Rejected = 0;
            Notify("");
        });
    }

    public void Attach(EventStream stream, ProjectVersion? project)
    {
        if (_reader != null) throw new InvalidOperationException("模拟事件源已占用。");
        _reader = stream.Attach(project);
        Notify(nameof(Visible));
    }

    public void Detach(Guid run)
    {
        if (_reader == null || run != _reader.Run) return;
        _reader.Dispose();
        _reader = null;
        Notify(nameof(Visible));
    }

    public void Append(IReadOnlyList<BusinessEvent> batch)
    {
        foreach (var item in batch)
        {
            if (_reader?.Accept(item) != true)
            {
                Rejected++;
                continue;
            }
            if (_history.Count == Capacity) { _history.Dequeue(); Overwritten++; }
            _history.Enqueue(item);
        }
        Refresh();
    }

    private void Refresh()
    {
        if (!Frozen)
        {
            Rows = [.. _history.Reverse().Where(e => Filter.Length == 0 ||
                $"{e.Target} {e.Point} {e.Group} {e.Dpt} {e.Kind} {e.Quality} {e.Value} {e.Details}"
                    .Contains(Filter, StringComparison.OrdinalIgnoreCase))];
            Notify(nameof(Rows));
        }
        Notify(nameof(Header));
        Notify(nameof(Visible));
    }
}
