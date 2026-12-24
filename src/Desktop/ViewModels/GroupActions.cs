using Knx.Application;
using Knx.Core.Contracts;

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

    public string ConfirmationEvidence
    {
        get
        {
            if (!IsGroup || Selected?.Record is not { Frame.Kind: FrameKind.Request } row) return "";
            var other = _workspace.Bus.LinkedConfirmation(row);
            return other == null ? "未见可唯一关联的链路确认，设备状态待查。" :
                $"关联 {row.Capture.Input.CorrelationId} → 总线 #{other.Capture.Sequence} · {other.LinkResult}。无设备状态结论。";
        }
    }

    private void LocateRow()
    {
        var result = GroupLocator.Locate(_workspace, Position);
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
        () => IsGroup && !_exporting && _chooseExport != null && Count > 0);

    private async Task ExportAsync(bool filtered)
    {
        var source = Buffer;
        var snapshot = source.Snapshot(filtered);
        _exporting = true;
        ExportStatus = "已截取群组快照。";
        RefreshExport();
        try
        {
            var path = _chooseExport!(filtered);
            if (string.IsNullOrEmpty(path)) { ExportStatus = "已取消导出。"; return; }
            ExportStatus = "正在后台保存…";
            Notify(nameof(ExportStatus));
            int count = await snapshot.SaveAsync(path);
            ExportStatus = $"{snapshot.Taken:HH:mm:ss.fff} {(filtered ? "筛选结果" : "全部留存")}已保存 {count} 条。";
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
