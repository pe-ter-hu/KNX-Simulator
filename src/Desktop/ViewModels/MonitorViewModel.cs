using System.Runtime.CompilerServices;
using Knx.Application;
using Knx.Diagnostics;

namespace Knx.ViewModels;

public sealed partial class MonitorViewModel : Bindable
{
    private IMonitorWorkspace _workspace;
    // 按不可变的记录实例复用。解释改变时记录会替换，旧记录被覆盖后可随快照一起回收。
    private readonly ConditionalWeakTable<MonitorRecord, RowViewModel> _rowViews = new();
    private MonitorBuffer _buffer;
    private IReadOnlyList<MonitorRecord>? _lastVisible;
    private string _notice = "";
    private RowViewModel? _selected;
    private string _address = "", _keyword = "", _service = "全部服务", _direction = "全部方向";

    public MonitorViewModel(IMonitorWorkspace workspace, MonitorKind kind, Func<string, bool>? confirm = null,
        Func<bool, string?>? chooseExport = null)
    {
        _workspace = workspace;
        IsGroup = kind == MonitorKind.Group;
        _buffer = Buffer;
        _chooseExport = chooseExport;
        Editor = new(confirm ?? (_ => false));
        Editor.Attach(IsGroup ? workspace : null);
        UseSwitch = new(() => Reinterpret("1.001"), CanInterpret);
        UseCount = new(() => Reinterpret("5.010"), CanInterpret);
        Locate = new(LocateRow, () => !Paused);
        ExportAll = ExportCommand(false);
        ExportFiltered = ExportCommand(true);
        Columns = _standard = IsGroup ? ColumnOption.Group() : ColumnOption.Bus();
        Record = new(() => { _workspace.Record(kind, !Recording); Update(); },
            () => Recording || _workspace.CanRecord(kind));
        // 冻结只取画面快照，慢筛选不持有在线分发锁。
        Pause = new(() => { if (Paused) Buffer.Resume(); else Buffer.Pause(); Update(); });
        Clear = new(() => { _workspace.Change(Buffer, Buffer.Clear); Selected = null; Parameters = ""; _notice = LocationStatus = Position = ""; Editor.Reset(); Update(); });
        Reset = new(() =>
        {
            _address = _keyword = "";
            _service = Services[0];
            _direction = Directions[0];
            ClearBusFilter();
            ApplyFilter();
        });
        ShowAll = new(() => { foreach (var option in Columns) option.Shown = true; });
        Take = new(() =>
        {
            if (!Buffer.Contains(Selected!.Record.Capture.Key)) { Update(); return; }
            Editor.Take(Selected.Record);
            Parameters = $"目标 {Editor.Target}    DPT {Editor.Dpt}";
            Notify(nameof(Parameters));
        }, CanInterpret);
        UsePercent = new(() => Reinterpret("5.001"), CanInterpret);
        UseDefault = new(() => Reinterpret(null), CanInterpret);
        Editor.PropertyChanged += (_, _) => RefreshSelection();
    }

    internal void Use(IMonitorWorkspace workspace) => _workspace = workspace;
    private bool Online => _workspace is OnlineWorkspace;
    private MonitorBuffer Buffer => IsGroup ? _workspace.Group : _workspace.Bus;
    public bool IsGroup { get; }
    public ColumnOption[] Columns { get; private set; }
    public IReadOnlyList<RowViewModel> Rows { get; private set; } = [];
    public string[] Services { get; } = ["全部服务", "组读", "组写", "组响应", "链路确认", "个体连接", "短确认", "解析失败", "其他"];
    public string[] Directions { get; } = ["全部方向", "RX", "TX", "未知"];
    public string Parameters { get; private set; } = "";
    public bool Recording => Buffer.Recording;
    public bool Paused => Buffer.Paused;
    public string RecordLabel => Recording ? "停止记录" : "开始记录";
    public string PauseLabel => Paused ? "恢复显示" : "暂停显示";
    public string State
    {
        get
        {
            if (_workspace is OnlineWorkspace live && live.Status is { Session: null } status)
                return $"{status.State} · {(Recording ? "记录已开启" : "已停止记录")}";
            if (_workspace.Current is not { } session) return "未连接 · 已停止记录";
            if (IsGroup && session.Mode == Core.Contracts.Mode.BusMonitor)
                return _workspace is ReplayWorkspace ? "原始历史 · 群组已停用" : Online ? "总线独占 · 群组已暂停" : "模拟独占 · 群组已停用";
            if (!_workspace.CanRecord(Buffer.Kind)) return Online ? "接口能力不足" : "模拟独占 · 群组已停用";
            return Recording ? "正在记录" : "已停止记录";
        }
    }
    private string GapHint => !_workspace.Bus.Incomplete ? "" : _workspace is ReplayWorkspace
        ? "历史证据不完整，不能确定唯一关联 · " : "总线留存有缺口，受影响会话不能确定唯一关联 · ";
    public string DisplayState => GapHint + (Paused ?
        $"画面已暂停，新增 {Buffer.AddedWhilePaused}，覆盖 {Buffer.CoveredWhilePaused}。筛选在恢复后生效。" :
        "实时显示" + (Buffer.LastResumeLoss is long n ? $" · 暂停期间覆盖 {n}" : "") + _notice);
    public string ViewLabel => IsGroup ? "群组监视器" : _workspace is ReplayWorkspace ?
        (_workspace.LastMode == Core.Contracts.Mode.Link ? "历史链路视图" : "历史总线视图 · 按行核对原模式") :
        Online ? _workspace.LastMode == Core.Contracts.Mode.BusMonitor ? "原始总线视图 · 独占只听" :
        "链路视图  ·  接口未提供物理 ACK" : _workspace.LastMode switch
    {
        Core.Contracts.Mode.Link => "链路视图  ·  L/1  ·  接口未提供物理 ACK",
        Core.Contracts.Mode.BusMonitor => "原始总线视图  ·  R/1  ·  模拟独占",
        _ => "总线监视器"
    };
    public string Address { get => _address; set { if (Set(ref _address, value)) ApplyFilter(); } }
    public string Keyword { get => _keyword; set { if (Set(ref _keyword, value)) ApplyFilter(); } }
    public string Service { get => _service; set { if (value != null && Set(ref _service, value)) ApplyFilter(); } }
    public string Direction { get => _direction; set { if (value != null && Set(ref _direction, value)) ApplyFilter(); } }
    public string Received => _workspace is ReplayWorkspace ? $"{_workspace.Received}（原 RX {_workspace.Rx} / TX {_workspace.Tx}，实发 0）" : Online ? $"RX {_workspace.Rx:N0} / TX {_workspace.Tx:N0}" : $"{_workspace.Received:N0}  (RX {_workspace.Rx} / TX {_workspace.Tx})";
    public int Count => Buffer.Count;
    public long Appended => Buffer.Appended;
    public long Errors => Buffer.Errors;
    public long Dropped => _workspace.Dropped;
    public long Overwritten => Buffer.Overwritten;
    public int Capacity => Buffer.Capacity;
    public string KeywordHint => "样例编号、地址、可信名称、帧类型、服务、方向、确认、异常、关联号、备注、原始 HEX，" +
        (IsGroup ? "以及当前群组 DPT 和解释值。" : "以及样例原有的 DPT 和解释值。群组页手选不影响总线查询。");
    public string EmptyHint => Count > 0 && !Paused ? "没有符合筛选条件的记录" :
        Paused ? "画面已暂停，恢复后显示留存记录" :
        _workspace is ReplayWorkspace ? "历史文件 · 开启记录后开始回放" :
        Online && _workspace.Current == null ? Recording ? "记录已开启，可随时停止" : "已停止记录，接口就绪后可开启" :
        Online && _workspace.LastMode == Core.Contracts.Mode.BusMonitor ?
            IsGroup ? "独占只听期间，群组分发已暂停" :
                Recording ? "正在记录，等待原始总线帧" : "点击「开始记录」接收原始总线帧" :
        Online ? (Recording ? "正在记录，等待链路报文" : "点击「开始记录」接收链路报文") :
        _workspace.Current == null ? "先载入离线样例，再在本页开始记录" :
        !_workspace.CanRecord(Buffer.Kind) ? "模拟独占期间，仅总线监视器接收数据" :
        Recording ? "正在记录，请在上方输入样例" : "点击「开始记录」后，再输入样例";
    public RowViewModel? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            LocationStatus = "";
            Notify(nameof(LocationStatus));
            Notify(nameof(ConfirmationEvidence));
            if (value != null && _notice.Length != 0)
            {
                _notice = "";
                Notify(nameof(DisplayState));
            }
            Parameters = "";
            Notify(nameof(Parameters));
            RefreshSelection();
        }
    }

    public ActionCommand Record { get; }
    public ActionCommand Pause { get; }
    public ActionCommand Clear { get; }
    public ActionCommand Reset { get; }
    public ActionCommand ShowAll { get; }
    public ActionCommand Take { get; }
    public ActionCommand UsePercent { get; }
    public ActionCommand UseDefault { get; }

    private bool CanInterpret() => IsGroup && !Paused && Editor.Editable && Selected != null &&
        ReferenceEquals(Selected.Record.Capture.Session, _workspace.Current) && Selected.Record.Frame.IsGroup &&
        Selected.Record.Frame.Destination.State == Core.Contracts.Availability.已提供;
    private void Reinterpret(string? manual)
    {
        if (!_workspace.SetSampleDpt(Selected!.Record, manual)) return;
        Parameters = LocationStatus = "";
        Editor.Reset();
        Update();
    }

    private void ApplyFilter()
    {
        LocationStatus = "";
        Buffer.Filter = new(Address, Service == Services[0] ? "" : Service, Direction == Directions[0] ? "" : Direction == "未知" ? "Unknown" : Direction, Keyword)
        {
            Type = Type == Types[0] ? "" : Type, Ack = Ack == Acks[0] ? "" : Ack,
            Repeated = Repeat == Repeats[0] ? "" : Repeat, ErrorsOnly = ErrorsOnly
        };
        Update();
    }

    private void RefreshSelection()
    {
        Locate.Refresh();
        ExportAll.Refresh();
        ExportFiltered.Refresh();
        Take.Refresh();
        UseSwitch.Refresh();
        UseCount.Refresh();
        UsePercent.Refresh();
        UseDefault.Refresh();
    }

    public void Update()
    {
        Editor.Attach(IsGroup ? _workspace : null);
        if (_buffer != Buffer)
        {
            _buffer = Buffer;
            _rowViews.Clear();
            if (!_exporting) ExportStatus = "";
            _lastVisible = null;
            _selected = null;
            _notice = Parameters = _address = _keyword = LocationStatus = Position = "";
            _service = Services[0];
            _direction = Directions[0];
            ClearBusFilter();
        }
        var visible = Buffer.Visible();
        // WPF 更换 ItemsSource 时可能回写空选择。只按原捕获键重定位，不按行下标跳转。
        if (!ReferenceEquals(visible, _lastVisible) &&
            (visible.Count != Rows.Count || Rows.Where((r, i) => !ReferenceEquals(r.Record, visible[i])).Any()))
        {
            var key = Selected?.Record.Capture.Key;
            var next = new RowViewModel[visible.Count];
            for (int i = 0; i < next.Length; i++)
                next[i] = _rowViews.GetValue(visible[i], static record => new RowViewModel(record));
            Rows = next;
            _selected = key == null ? null : Rows.FirstOrDefault(r => r.Record.Capture.Key == key);
            if (key != null && _selected == null)
            {
                LocationStatus = "";
                if (!Buffer.Contains(key.Value)) _notice = " · 所选记录已覆盖";
                Parameters = "";
            }
        }
        _lastVisible = visible;
        Notify("");
        Record.Refresh();
        RefreshSelection();
    }
}
