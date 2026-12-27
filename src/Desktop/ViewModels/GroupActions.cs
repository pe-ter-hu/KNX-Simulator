using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.ViewModels;

public sealed partial class MonitorViewModel
{
    private readonly Func<bool, string?>? _chooseExport;
    private bool _exporting;
    public GroupEditor Editor { get; }
    public ActionCommand UseSwitch { get; }
    public ActionCommand UseCount { get; }
    public ActionCommand Locate { get; }
    public ActionCommand ExportAll { get; }
    public ActionCommand ExportFiltered { get; }
    public Task ExportTask { get; private set; } = Task.CompletedTask;
    public string ExportStatus { get; private set; } = "";
    public string Position
    {
        get => field;
        set
        {
            if (!Set(ref field, value)) return;
            LocationStatus = "";
            Notify(nameof(LocationStatus));
        }
    } = "";
    public string LocationStatus { get; private set; } = "";
    public string Pipeline => _workspace is OnlineWorkspace live
        ? $"本会话 RX {live.Rx} / TX {live.Tx} · 已解析 {live.Parsed}（含异常 {live.ParseErrors}）· 入队丢弃 {live.Dropped} · 协议异常 {live.Protocol.Errors}"
        : $"本会话输入 {_workspace.Received} · 已解析 {_workspace.Received - _workspace.Dropped} · 入队丢弃 {_workspace.Dropped}";

    public string DispatchInfo => $"{Pipeline}\n群组自清除后累计追加 {Appended} · 覆盖 {Overwritten} · 留存 {Count} · 画面 {Rows.Count}。无独立呈现时间证据。";

    internal void RefreshConfirmation() => Notify(nameof(ConfirmationEvidence));

    public string ConfirmationEvidence
    {
        get
        {
            if (!IsGroup || Selected?.Record is not { Frame.Kind: FrameKind.Request } row) return "";
            var other = _workspace.Bus.LinkedConfirmation(row, out var status);
            if (other != null)
                return $"关联 {row.Capture.Input.CorrelationId} → 总线 #{other.Capture.Sequence} · {other.LinkResult}。无设备状态结论。";
            return status switch
            {
                ConfirmationStatus.未确认 => "未确认。总线留存中未见匹配的后续确认，设备状态待查。",
                ConfirmationStatus.多个请求 => "关联歧义。多个请求对应同一确认，未见可唯一关联的证据。",
                ConfirmationStatus.多个确认 => "关联歧义。多个确认对应同一请求，未见可唯一关联的证据。",
                ConfirmationStatus.请求方向异常 => "请求方向异常。需要明确的 TX 证据，关联待查。",
                ConfirmationStatus.确认方向异常 => "确认方向异常。需要明确的 RX 证据，关联待查。",
                ConfirmationStatus.缺少关联号 => "证据不足。请求缺少关联号，不能根据时间推定确认。",
                ConfirmationStatus.请求未留存 => "证据不足。总线未留存该请求，请核对记录开关、清除和覆盖。",
                ConfirmationStatus.证据不足 when _workspace is ReplayWorkspace && _workspace.Bus.Incomplete =>
                    "历史证据不完整。请核实回放进度、停录、清除、筛选及文件版本，不能确定唯一关联。",
                _ => "证据不足。请核对捕获缺口、覆盖及字段可信度，关联待查。"
            };
        }
    }

    private void LocateRow()
    {
        var result = GroupLocator.Locate(_workspace, Position, Buffer.Kind);
        if (result.Key is { } key)
        {
            Update();
            var row = Rows.FirstOrDefault(r => r.Record.Capture.Key == key);
            if (row != null) Selected = row;
            else result = new(null, "留存记录已变化，请重新定位。");
        }
        LocationStatus = result.Detail;
        Notify(nameof(LocationStatus));
    }

    private ActionCommand ExportCommand(bool filtered) => new(() => ExportTask = ExportAsync(filtered),
        () => !_exporting && _chooseExport != null && Count > 0);

    private async Task ExportAsync(bool filtered)
    {
        var source = Buffer;
        var group = IsGroup ? source.Snapshot(filtered) : null;
        var bus = IsBus ? source.BusSnapshot(filtered) : null;
        var taken = group?.Taken ?? bus!.Taken;
        _exporting = true;
        ExportStatus = IsGroup ? "已截取群组快照。" : "已截取总线快照。";
        RefreshExport();
        try
        {
            var path = _chooseExport!(filtered);
            if (string.IsNullOrEmpty(path)) { ExportStatus = "已取消导出。"; return; }
            ExportStatus = "正在后台保存…";
            Notify(nameof(ExportStatus));
            int count = await (group?.SaveAsync(path) ?? bus!.SaveAsync(path));
            ExportStatus = $"{taken:HH:mm:ss.fff} {(filtered ? "筛选结果" : "全部留存")}已保存 {count} 条。";
        }
        catch (Exception e) { ExportStatus = $"导出失败，缓存未改动。{e.Message}"; }
        finally
        {
            if (!ReferenceEquals(source, Buffer)) ExportStatus = $"上一工作区 · {ExportStatus}";
            _exporting = false;
            RefreshExport();
        }
    }

    private void RefreshExport()
    {
        Notify(nameof(ExportStatus));
        ExportAll.Refresh();
        ExportFiltered.Refresh();
    }
}
