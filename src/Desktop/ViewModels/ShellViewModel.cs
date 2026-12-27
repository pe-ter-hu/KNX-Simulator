using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.ViewModels;

public sealed partial class ShellViewModel : Bindable
{
    public GroupIndex? Index { get; init; }
    private readonly OfflineWorkspace _workspace;
    private readonly Func<string, bool> _confirm;
    private readonly ILinkProvider? _provider;
    private OnlineWorkspace? _live;
    private string _notice = "";
    private string _lastReleaseWarning = "";
    private bool _busy, _closed;
    private (ConnectionStatus?, long, long, long, long, bool, bool) _last;
    public Task Pending { get; private set; } = Task.CompletedTask;

    public ShellViewModel(OfflineWorkspace workspace, Func<string, bool> confirm, ILinkProvider? provider = null,
        Func<bool, string?>? chooseExport = null, Func<bool, string?>? chooseBus = null,
        Func<string?>? chooseHistory = null, Func<string?>? chooseProject = null)
    {
        _workspace = workspace;
        _confirm = confirm;
        _provider = provider;
        Sources = provider == null ? ["离线 L · 链路", "离线 R · 模拟独占"] :
            ["离线 L · 链路", "离线 R · 模拟独占", "IP · Tunneling", "IP · Routing", "KNX USB"];
        Group = new(workspace, MonitorKind.Group, confirm, chooseExport);
        Bus = new(workspace, MonitorKind.Bus, confirm, chooseBus);
        SetupHistory(chooseHistory);
        SetupProject(chooseProject);
        Load = new(() => Pending = SwitchAsync(false), () => !_busy && !_closed && SourceIndex >= 0 && !ShowPlayback);
        End = new(() => Pending = SwitchAsync(true), () => !_busy &&
            (ShowPlayback || workspace.Current != null || _live != null && _live.Status.State != ConnectionState.未连接));
        RefreshPorts = new(Enumerate, () => SelectingLive && !_busy);
        ExitExclusive = new(Exit, () => Exclusive && !_busy);
        Step = new(() => Inject(1), () => workspace.Remaining > 0);
        Fill = new(() => Inject(workspace.Remaining), () => workspace.Remaining > 0);
    }

    public MonitorViewModel Group { get; }
    public MonitorViewModel Bus { get; }
    public string[] Sources { get; }
    public int SourceIndex
    {
        get => field;
        set
        {
            if (_busy || value < 0 || value >= Sources.Length || !Set(ref field, value)) return;
            Ports = [];
            SelectedPort = null;
            Remote = value == 3 ? "224.0.23.12" : "";
            UdpPort = "3671";
            RoutingSource = "";
            _notice = "";
            Notify("");
            RefreshPorts.Refresh();
        }
    }
    public bool CanSelect => !_busy;
    public bool ShowSources => !ShowPlayback;
    public bool SelectingLive => ShowSources && SourceIndex >= 2;
    public bool SelectingRouting => SourceIndex == 3;
    public string RoutingSource { get => field; set => Set(ref field, value); } = "";
    public bool SelectingIp => SourceIndex is 2 or 3;
    public bool ShowIndex => ShowSources && !SelectingLive;
    public bool ShowOffline => _live == null && _replay == null;
    public string LoadLabel => SelectingLive ? "连接接口" : "载入会话";
    public string EndpointLabel => SourceIndex == 3 ? "组播地址" : "网关地址";
    public IReadOnlyList<PortChoice> Ports { get; private set; } = [];
    public PortChoice? SelectedPort { get => field; set => Set(ref field, value); }
    public string Remote { get => field; set => Set(ref field, value); } = "";
    public string UdpPort { get => field; set => Set(ref field, value); } = "3671";
    public bool IncludeIndex { get => field; set => Set(ref field, value); } = true;
    public int ActiveTab
    {
        get => field;
        set
        {
            // 离线清除总线后可能不再有新输入。切回群组只刷新关联提示，不改选择或记录。
            if (Set(ref field, value) && value == 0) Group.RefreshConfirmation();
        }
    }
    public bool Exclusive => _workspace.Current?.Mode == Mode.BusMonitor;
    public string State => _replay != null ? (ShowPlayback ? $"历史 · {_replay.State} · 禁止发送" : "未连接 · 禁止发送") :
        _live != null ? $"{_live.Status.State}  ·  " + (_live.Current?.Capabilities switch
    {
        { GroupRead: Support.Yes, GroupWrite: Support.Yes } => "可手动读写",
        { GroupRead: Support.Yes } => "可手动读取",
        { GroupWrite: Support.Yes } => "可手动写入",
        _ => "禁止发送"
    }) :
        _workspace.Current is not { } s ? "未连接  ·  禁止发送" :
        $"离线就绪  ·  {s.Snapshot}  ·  {(Exclusive ? "模拟独占" : "链路")}  ·  禁止发送";
    public string SessionInfo => _replay != null ? $"{_replay.Current?.SessionId} · {_replay.Current?.Evidence}{_lastReleaseWarning}" :
        _live != null ?
        $"{_live.Status.Detail}\n{_live.Current?.SessionId}  ·  最近中断 {_live.LastFault}\n" +
        $"解析 {_live.Parsed}，异常 {_live.ParseErrors}，协议事件 {_live.Protocol.Count}，协议异常 {_live.Protocol.Errors}，恢复 {_live.Recoveries}" +
        PreviousSession(_live) + _lastReleaseWarning :
        _workspace.Current is not { } s ? _workspace.SendRestriction :
        $"{s.Origin} / {s.Mode}  {s.SessionId}\n能力依据为内置样例 {s.Snapshot}，仅供离线诊断。\n" +
        (s.Mode == Mode.Link ? "仅链路帧，无物理 ACK 证据。" : "仅模拟总线独占，ACK 只来自独立短帧。") +
        $"\n{_workspace.SendRestriction}" + _lastReleaseWarning;
    private static string PreviousSession(OnlineWorkspace live)
    {
        if (live.CompletedSessions.LastOrDefault() is not { } last) return "";
        return $"\n已结束 {last.Session.SessionId} · {last.EndReason}\n" +
            $"RX {last.Rx} / TX {last.Tx}，解析 {last.Parsed}，异常 {last.ParseErrors}，丢弃 {last.Dropped}，" +
            $"协议事件 {last.ProtocolEvents}，协议异常 {last.ProtocolErrors}。{last.Release?.Detail ?? last.LastProtocolError}";
    }
    public string IndexState => _replay != null ? "历史证据" : Projects.Editor.Current is { } work ? $"本地 {work.Data.Name} · r{work.Data.Revision}" : Projects.Current.Project is { } p ? $"工程 {p.Name} · {p.ProjectId}" : _live != null ? Index?.Revision ?? "无工程" : _workspace.Current == null ? "未载入" :
        _workspace.WithIndex ? "样例只读索引" : "无工程";
    public string Message => _notice != "" ? _notice : _live != null ?
        _live.Current != null && _live.ModeNotice != "" ? _live.ModeNotice : _live.Status.Detail :
        _replay != null ? ShowPlayback ? "转在线前请先结束回放会话。" : "历史会话已结束，保留记录。" : _workspace.Message;
    public string Remaining => $"剩余 {_workspace.Remaining} 条";
    public ActionCommand Load { get; }
    public ActionCommand End { get; }
    public ActionCommand RefreshPorts { get; }
    public ActionCommand ExitExclusive { get; }
    public ActionCommand Step { get; }
    public ActionCommand Fill { get; }
    private Transport Kind => SourceIndex switch { 2 => Transport.Tunneling, 3 => Transport.Routing, _ => Transport.Usb };

    private void Enumerate()
    {
        SelectedPort = null;
        Ports = [];
        try
        {
            Ports = _provider!.List(Kind);
            _notice = Ports.Count == 0 ? "未找到可用接口，请检查设备或网卡。" : "请选择接口，再点击连接。";
        }
        catch (Exception error) { _notice = $"枚举失败。{error.Message}"; }
        Update();
    }

    private static bool TrySource(string text, out ushort source)
    {
        source = 0;
        if (text.Length == 0) return true;
        if (text.Split('.') is not [var area, var line, var device] ||
            !byte.TryParse(area, out var a) || a > 15 || !byte.TryParse(line, out var l) || l > 15 ||
            !byte.TryParse(device, out var d) || d == 0) return false;
        source = (ushort)(a << 12 | l << 8 | d);
        return text == Frame.Individual(source);
    }

    private async Task SwitchAsync(bool end)
    {
        LinkOptions? options = null;
        bool raw = SourceIndex == 1;
        bool index = IncludeIndex;
        if (!end)
        {
            if (SelectingLive)
            {
                int port = 3671;
                if (SelectedPort == null || !Ports.Contains(SelectedPort) ||
                    SelectingIp && (Remote.Length == 0 || !int.TryParse(UdpPort, out port) || port is < 1 or > 65535))
                {
                    _notice = "请刷新并选择接口，检查地址和 UDP 端口。";
                    Update();
                    return;
                }
                if (!TrySource(SelectingRouting ? RoutingSource : "", out ushort source))
                {
                    _notice = "路由源物理地址须为 0～15.0～15.1～255，留空仅接收。";
                    Update();
                    return;
                }
                options = new(Kind, SelectedPort.Id, Remote, port, source);
            }
            string reminder = raw ? "R 仅模拟总线独占，群组页将停止接收。\n" :
                options != null ? $"将连接 {SelectedPort!.Label} {options.Remote}。\n" : "";
            if (options is { Kind: Transport.Routing })
                reminder += options.RoutingSource == 0 ? "路由未填写源地址，仅接收。\n" :
                    $"请确认源物理地址 {Frame.Individual(options.RoutingSource)} 已分配且唯一。\n";
            if (_replay != null || raw || options != null || _live != null || _workspace.Current != null || _workspace.Group.Count + _workspace.Bus.Count > 0)
            {
                if (!_confirm(reminder + "新会话将重置两页记录、筛选和计数，且默认停止记录。继续载入？"))
                {
                    if (_live == null)
                    {
                        SourceIndex = Exclusive ? 1 : 0;
                        if (_workspace.Current != null) IncludeIndex = _workspace.WithIndex;
                    }
                    return;
                }
            }
        }
        _busy = true;
        _notice = "";
        Update();
        try
        {
            if (_live != null)
            {
                await _live.DisposeAsync();
                if (_live.ReleaseFailed || _closed || end) return;
                _lastReleaseWarning = _live.Protocol.Release is { Outcome: ReleaseOutcome.已拒绝 or
                    ReleaseOutcome.超时 or ReleaseOutcome.通信异常 } release ? $"\n上次连接已释放本地资源。{release.Detail}" : "";
                _live = null;
            }
            if (end) { _replay?.End(); _workspace.End(); return; }
            _replay = null;
            if (options != null)
            {
                _workspace.End();
                _live = new(_provider!, options) { Index = Index, Projects = Projects };
                Group.Use(_live);
                Bus.Use(_live);
                _live.Connect();
                ActiveTab = 0;
            }
            else
            {
                Group.Use(_workspace);
                Bus.Use(_workspace);
                if (_workspace.Open(raw ? Mode.BusMonitor : Mode.Link, index, true)) ActiveTab = raw ? 1 : 0;
            }
        }
        catch (Exception error) { _notice = $"切换失败。{error.Message}"; }
        finally { _busy = false; Update(); }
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

    public void RefreshLive()
    {
        if (_closed) return;
        if (_replay != null) { PumpHistory(); return; }
        if (_live == null) return;
        var now = (_live.Status, _live.Parsed, _live.Protocol.Count, _live.Dropped,
            _live.Bus.Appended + _live.Group.Appended, _live.Bus.Recording, _live.Group.Recording);
        if (_last == now) return;
        _last = now;
        Update();
    }

    private void Update()
    {
        Group.Update();
        Bus.Update();
        Notify("");
        Load.Refresh();
        End.Refresh();
        RefreshPorts.Refresh();
        ExitExclusive.Refresh();
        Step.Refresh();
        Fill.Refresh();
        OpenHistory.Refresh();
        SwitchMode.Refresh();
        Play.Refresh();
        StopReplay.Refresh();
        PauseReplay.Refresh();
    }

    public void Close() => CloseAsync().GetAwaiter().GetResult();

    public async Task CloseAsync()
    {
        _closed = true;
        _fileStop.Cancel();
        _replay?.End();
        _workspace.End();
        if (_live != null) await _live.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(Group.ExportTask, Bus.ExportTask).ConfigureAwait(false);
    }
}
