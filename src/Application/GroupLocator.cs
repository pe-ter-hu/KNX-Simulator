using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Application;

public sealed record Location(CaptureKey? Key, string Detail);

// 以实际捕获键定位。重连后序号可能重复，不得将相邻行或另一会话的同号行当作证据。
public static class GroupLocator
{
    public static Location Locate(IMonitorWorkspace workspace, string query, MonitorKind kind = MonitorKind.Group)
    {
        var parts = query.Trim().Split('/');
        Guid? session = workspace.Current?.SessionId;
        if (parts.Length == 2 && Guid.TryParse(parts[0], out var specified)) session = specified;
        else if (parts.Length != 1) return new(null, "请输入序号或完整会话 ID/序号。");
        if (!ulong.TryParse(parts[^1], System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var sequence) || sequence == 0)
            return new(null, "请输入正整数序号。");
        bool group = kind == MonitorKind.Group;
        string label = group ? "群组" : "总线";
        var page = group ? workspace.Group : workspace.Bus;
        if (page.Paused) return new(null, "画面已暂停，请恢复后再定位。");
        var rows = group ? page.Snapshot(false).Retained : page.BusSnapshot(false).Retained;
        var matches = rows.Where(r => r.Capture.Sequence == sequence &&
            (session == null || r.Capture.Session.SessionId == session)).Take(2).ToArray();
        if (matches.Length > 1) return new(null, "存在多个会话的同号记录，请指定会话 ID/序号。");
        if (matches.Length == 1)
        {
            var row = matches[0];
            var key = row.Capture.Key;
            if (!page.Filter.Matches(row))
                return new(null, $"#{sequence} 已留存，当前筛选隐藏了该行。可重置筛选后再定位。");
            return new(key, $"#{sequence} 已捕获、解析并记入{label}，符合筛选。{row.Issue}");
        }

        if (workspace.Current is not { } current || current.SessionId != session)
            return new(null, $"该会话无匹配的{label}留存记录。请核实会话、停止或覆盖情况。");
        if (workspace is OnlineWorkspace live && live.Loss.Any(l => sequence >= l.First && sequence <= l.Last) ||
            workspace is OfflineWorkspace offline && offline.Loss.Any(l => sequence >= l.First && sequence <= l.Last))
            return new(null, $"#{sequence} 已捕获，在会话入队时丢弃。");
        if (!group) return new(null, $"#{sequence} 总线未留存，请核实输入、记录开关、清除或覆盖。");
        var bus = workspace.Bus.Find(new(current.InterfaceId, current.SessionId, sequence));
        if (bus != null)
        {
            if (bus.Frame.Status != ParseStatus.完整)
                return new(null, $"#{sequence} {bus.Frame.Status}解析，{bus.Frame.Error}。{bus.Frame.Reason}。仅供总线诊断。");
            if (!bus.Frame.IsGroup)
                return new(null, $"#{sequence} {bus.Frame.Service}，不符合群组分发条件。{bus.LinkResult}");
            return new(null, $"#{sequence} 总线已解析，群组未留存。请核对记录开关、清除和覆盖。");
        }
        return new(null, $"#{sequence} 未找到留存证据，原因待查。请核对接口输入、解析、记录和覆盖。");
    }
}
