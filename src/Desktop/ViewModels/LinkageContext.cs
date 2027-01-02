using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Projects;

namespace Knx.ViewModels;

public sealed record LinkageContext(CheckedProject? Project, Func<bool> Current, Session? Live, Func<GroupSnapshot>? Rows);

public sealed partial class ShellViewModel
{
    public LinkageContext LinkageContext()
    {
        var context = ReadContext();
        var session = _live?.Current;
        var live = _live;
        var offline = _workspace.Current;
        var source = SourceIndex;
        bool Valid() => context.IsCurrent() && !_busy && !ShowPlayback && !Exclusive && source == SourceIndex &&
            ReferenceEquals(offline,_workspace.Current) && ReferenceEquals(live,_live) &&
            (live == null || session is { Mode: Mode.Link, Origin: Origin.Online } && ReferenceEquals(live.Current,session));
        if (!Valid()) throw new InvalidOperationException("请退出回放、独占或等待连接稳定");
        return new(Projects.Editor.Current,Valid,session,live == null ? null : () => live.Group.Snapshot(false));
    }
}

public sealed partial class MonitorViewModel
{
    public string[] LinkRows { get; private set; } = [];
    public bool HasLinks => IsGroup && LinkRows.Length > 0;
    public void ShowLinkRows(string[] rows)
    {
        if (!IsGroup) return;
        LinkRows = rows;
        Notify(nameof(LinkRows));
        Notify(nameof(HasLinks));
    }
}
