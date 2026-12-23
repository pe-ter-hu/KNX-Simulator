using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.ViewModels;

public sealed class ShellViewModel : Bindable
{
    private readonly OfflineWorkspace _workspace;
    private readonly Func<string, bool> _confirm;

    public ShellViewModel(OfflineWorkspace workspace, Func<string, bool> confirm)
    {
        _workspace = workspace;
        _confirm = confirm;
        Group = new(workspace, MonitorKind.Group);
        Bus = new(workspace, MonitorKind.Bus);
        Load = new(Open);
        End = new(() => { workspace.End(); Update(); }, () => workspace.Current != null);
        ExitExclusive = new(Exit, () => Exclusive);
        Step = new(() => Inject(1), () => workspace.Remaining > 0);
        Fill = new(() => Inject(workspace.Remaining), () => workspace.Remaining > 0);
    }

    public MonitorViewModel Group { get; }
    public MonitorViewModel Bus { get; }
    public string[] Sources { get; } = ["离线 L · 链路", "离线 R · 模拟独占"];
    public int SourceIndex { get => field; set => Set(ref field, value); }
    public bool IncludeIndex { get => field; set => Set(ref field, value); } = true;
    public int ActiveTab { get => field; set => Set(ref field, value); }
    public bool Exclusive => _workspace.Current?.Mode == Mode.BusMonitor;
    public string State => _workspace.Current is not { } s ? "未连接  ·  禁止发送" :
        $"离线就绪  ·  {s.Snapshot}  ·  {(Exclusive ? "模拟独占" : "链路")}  ·  禁止发送";
    public string SessionInfo => _workspace.Current is not { } s ? _workspace.SendRestriction :
        $"{s.Origin} / {s.Mode}  {s.SessionId}\n能力依据为内置样例 {s.Snapshot}，仅供离线诊断。\n" +
        (s.Mode == Mode.Link ? "仅链路帧，无物理 ACK 证据。" : "仅模拟总线独占，ACK 只来自独立短帧。") +
        $"\n{_workspace.SendRestriction}";
    public string IndexState => _workspace.Current == null ? "未载入" : _workspace.WithIndex ? "样例只读索引" : "无工程";
    public string Message => _workspace.Message;
    public string Remaining => $"剩余 {_workspace.Remaining} 条";
    public ActionCommand Load { get; }
    public ActionCommand End { get; }
    public ActionCommand ExitExclusive { get; }
    public ActionCommand Step { get; }
    public ActionCommand Fill { get; }

    private void Open()
    {
        bool raw = SourceIndex == 1;
        string reminder = raw ? "R 仅模拟总线独占，群组页将停止接收。\n" : "";
        if (raw || _workspace.Current != null || _workspace.Group.Count + _workspace.Bus.Count > 0)
        {
            if (!_confirm(reminder + "新会话将重置两页记录、筛选和计数，且默认停止记录。继续载入？"))
            {
                SourceIndex = Exclusive ? 1 : 0;
                if (_workspace.Current != null) IncludeIndex = _workspace.WithIndex;
                return;
            }
        }
        if (_workspace.Open(raw ? Mode.BusMonitor : Mode.Link, IncludeIndex, true)) ActiveTab = raw ? 1 : 0;
        Update();
    }

    private void Exit()
    {
        if (!_confirm("退出模拟独占？若存在前序 L，将新建空的离线 L 会话并重置两页记录，否则返回未连接并保留记录。")) return;
        _workspace.ExitExclusive();
        SourceIndex = 0;
        if (_workspace.Current != null) { IncludeIndex = _workspace.WithIndex; ActiveTab = 0; }
        Update();
    }

    private void Inject(int count)
    {
        if (_workspace.Current is not { } session) return;
        if (!_workspace.Bus.Recording && !_workspace.Group.Recording &&
            !_confirm("两页均未开始记录。本次输入只增加接收计数，不会补录。继续？")) return;
        if (_workspace.Advance(session, count)) Update();
    }

    private void Update()
    {
        Group.Update();
        Bus.Update();
        Notify("");
        End.Refresh();
        ExitExclusive.Refresh();
        Step.Refresh();
        Fill.Refresh();
    }

    public void Close() => _workspace.End();
}
