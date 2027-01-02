using System.Diagnostics;
using System.Globalization;
using System.IO;
using Knx.Linkage;
using Knx.Simulation;
using Knx.ViewModels;

namespace Knx.Desktop;

public sealed record PointRow(Point Point, PointState State)
{
    public string Origin => Point.Owner.Origin;
    public string Name => Point.Owner.Name;
    public string Address => Point.Key.Address;
    public string Object => Point.Port?.Name ?? Point.Key.Object;
    public string Identity => $"{Point.Owner.Id:N} / {Point.Key.Object} · {Point.Key.Definition}";
    public string Result => !Point.Owner.Enabled ? "停用" : State.Pending != null ? "待发送" : State.Sent?.Result ?? "—";
    public string Difference => State.Different switch { true => "有差异", false => "相符", null => "—" };
}

public sealed class LinkageViewModel : Bindable, IDisposable
{
    public static TransactionFence Transactions { get; } = new();
    private readonly Func<LinkageContext> _context;
    private readonly MonitorViewModel _group;
    private readonly string _root;
    private readonly MappingDocument _file;
    private readonly ConfigurationStore _virtual;
    private readonly Stopwatch _clock = new();
    private readonly CancellationTokenSource _stop = new();
    private ConfigurationStore.Revision _version;
    private LinkageContext? _scope;
    private Catalog? _catalog;
    private long _epoch;
    private bool _busy, _closed;
    private Task _release = Task.CompletedTask;
    private Entry? _last;
    private Guid? _displayed;
    public Task Work { get; private set; } = Task.CompletedTask;
    public LinkageRun? Run { get; private set; }
    public Func<string,bool> Confirm { get; set; } = _ => false;
    public bool Active => Run?.Active == true;
    public bool Editable => !Active && !_busy && _catalog != null;
    public bool Dirty { get; private set; }
    public string Status { get => field; private set => Set(ref field,value); } = "先读取当前工程和已保存的虚拟设备配置。";
    public string Header => _catalog == null ? "未载入" :
        $"{_scope!.Project?.Data.Name ?? "独立"} · r{_scope.Project?.Data.Revision}  /  {_catalog.Units.Length} 台设备  /  " +
        (_scope.Live == null ? "隔离替身" : "已有接口 · 只读群组记录");
    public string Meter => Run == null ? "未启动" :
        $"{(Active ? "运行中" : "已停止")}  +{Run.Elapsed} ms  ·  检查 {Run.Checks}  拒绝 {Run.Denied}  排队 {Run.Pending}  入口 {Run.Calls}  替身 TX {Run.Tx}";
    public FleetMode[] Modes { get; } = Enum.GetValues<FleetMode>();
    public FleetMode Mode { get => field; set { if (Set(ref field,value)) Halt("模式切换，旧任务和授权已清除"); } }
    public Flow[] Flows { get; } = Enum.GetValues<Flow>();
    public Flow Direction { get; set; }
    public string Delay { get; set; } = "0";
    public string Value { get; set; } = "1";
    public string Hex { get; set; } = "";
    public Point[] Points { get; private set; } = [];
    public string[] Devices { get; private set; } = [];
    public Point? From { get; set; }
    public Point? To { get; set; }
    public PointRow[] Rows { get; private set; } = [];
    public PointRow? Selected { get => field; set => Set(ref field,value); }
    public Route[] Maps { get; private set; } = [];
    public Route? Mapping { get => field; set { Set(ref field,value); Notify(nameof(Permission)); } }
    public string Permission => Mapping == null ? "" : _catalog!.Problem(Mapping) is { Length: > 0 } issue ? issue :
        Run?.Allowed(Mapping.Id) == true ? "本次运行已授权" : "未授权";
    public Entry[] Entries { get; private set; } = [];
    public ActionCommand Open { get; }
    public ActionCommand Recover { get; }
    public ActionCommand Save { get; }
    public ActionCommand Add { get; }
    public ActionCommand Delete { get; }
    public ActionCommand Toggle { get; }
    public ActionCommand Grant { get; }
    public ActionCommand Revoke { get; }
    public ActionCommand Start { get; }
    public ActionCommand Stop { get; }
    public ActionCommand Read { get; }
    public ActionCommand Send { get; }
    public ActionCommand Inject { get; }
    public ActionCommand Offline { get; }
    public ActionCommand Restore { get; }

    public LinkageViewModel(Func<LinkageContext> context,MonitorViewModel group,string root)
    {
        (_context,_group,_root) = (context,group,root);
        _file = new(root);
        _virtual = new(root);
        Open = new(() => Execute(() => Load(false)));
        Recover = new(() => Execute(() => Load(true)));
        Save = new(() => Execute(() =>
        {
            RequireEdit();
            if (Maps.Length == 0 && !Confirm("确认清空所有映射？")) return;
            _file.Save(_catalog!,Maps,true);
            Dirty = false;
            Status = "已保存独立映射，运行许可不保存。";
        }));
        Add = new(() => Execute(() =>
        {
            RequireEdit();
            if (From == null || To == null || !int.TryParse(Delay,out int delay))
                throw new InvalidDataException("选择源对象、目标对象和整数延时");
            var next = _catalog!.Map(From.Key,To.Key,Direction,delay);
            if (Maps.Length >= 512 || Maps.Any(m => m.From == next.From && m.To == next.To && m.Flow == next.Flow))
                throw new InvalidDataException("映射重复或达到上限");
            Maps = [.. Maps,next];
            Mapping = next;
            Dirty = true;
            Status = "方向已添加，需另行授权。";
        }));
        Delete = new(() => Execute(() => Modify(true)));
        Toggle = new(() => Execute(() => Modify(false)));
        Grant = new(() => Execute(() =>
        {
            var r = Running();
            var m = Mapping ?? throw new InvalidOperationException("请选择一个方向");
            if (!Confirm($"仅授权本次运行、所选方向。实物写端只使用隔离替身。\n{m.Label}\n{m.From.Device:N} → {m.To.Device:N}")) return;
            Status = r.Authorize(m.Id,true) ? "本方向已授权。" : r.Reason;
        }));
        Revoke = new(() =>
        {
            if (Mapping == null) return;
            Run?.Revoke(Mapping.Id);
            Status = "已撤销该方向排队动作和许可。";
            Refresh();
        });
        Start = new(() => Begin(StartAsync));
        Stop = new(() => Halt("已停止，授权与排队动作已清除。"));
        Send = new(() => Begin(() => Submit(false)));
        Read = new(() => Begin(() => Submit(true)));
        Offline = new(() => Execute(() => Running().SetOnline(Point().Owner,false)));
        Restore = new(() => Execute(() => Running().SetOnline(Point().Owner,true)));
        Inject = new(() => Begin(async () =>
        {
            var r = Running();
            var bytes = Convert.FromHexString(Hex.Replace(" ",""));
            Status = r.Inject(r.Run,bytes) ? "已记录替身输入。" : r.Reason;
            await r.FlushAsync();
        }));
    }

    private void Execute(Action action)
    {
        if (_busy || _closed) return;
        try { action(); }
        catch (Exception e) { Status = e.Message; }
        Refresh();
    }

    private void Begin(Func<Task> action)
    {
        if (!_busy && !_closed) Work = ExecuteAsync(action);
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        _busy = true;
        try { await action(); }
        catch (Exception e) { Status = e.Message; }
        finally { _busy = false; if (!_closed) Refresh(); }
    }

    private void Load(bool backup)
    {
        if (Active) throw new InvalidOperationException("请先停止运行");
        if (Dirty && !Confirm("丢弃未保存的映射变更并重新读取？")) return;
        var scope = _context();
        var version = _virtual.Inspect();
        var empty = new Catalog(scope.Project,Configuration.Empty);
        var catalog = version.Primary == null ? empty : new Catalog(scope.Project,_virtual.Load(empty.View).Config);
        var maps = _file.Open(backup);
        (_scope,_catalog,_version,Maps) = (scope,catalog,version,maps);
        Run = null;
        Selected = null;
        From = To = null;
        Mapping = Maps.FirstOrDefault();
        Dirty = backup;
        Points = [.. catalog.Points.Values.OrderBy(x => !x.Key.Physical).ThenBy(x => x.Owner.Address)
            .ThenBy(x => x.Port?.Number).ThenBy(x => x.Key.Object)];
        Devices = [.. catalog.Units.Select(x => $"{x.Origin}  ·  {x.Name}  {x.Address}  {x.Id:N}  " +
            (!x.Enabled ? "停用" : Points.Any(p => p.Owner == x) ? "已关联对象" : "无可用对象"))];
        int broken = maps.Count(x => catalog.Problem(x) != "");
        Status = $"已载入 {maps.Length} 条映射，失效 {broken} 条。请删除失效引用后手动重绑。所有方向未授权。";
    }

    private void Modify(bool delete)
    {
        var m = Mapping ?? throw new InvalidOperationException("请选择映射");
        if (Active && !delete && !m.Enabled) throw new InvalidOperationException("重新启用前请停止运行");
        Run?.Revoke(m.Id,disable:true,remove:delete);
        Maps = delete ? Maps.Where(x => x != m).ToArray() :
            Maps.Select(x => x == m ? x with { Enabled = !m.Enabled } : x).ToArray();
        Mapping = Maps.FirstOrDefault(x => x.Id == m.Id) ?? Maps.FirstOrDefault();
        Dirty = true;
        Status = "已修改映射，停止后可保存。";
    }

    private void RequireEdit()
    {
        if (Active || _scope?.Current() != true || !_file.IsCurrent() || _version != _virtual.Inspect())
            throw new InvalidOperationException("请停止联动并重新读取工程与配置");
    }

    private async Task StartAsync()
    {
        RequireEdit();
        var epoch = ++_epoch;
        await _release;
        var context = _scope!;
        var version = _version;
        var source = context.Live == null ? null : new PassiveSource(context.Live,context.Rows!);
        var run = await LinkageRun.StartAsync(_catalog!,Mode,new(_root,Transactions,
            () => !_closed && epoch == _epoch && context.Current() && _file.IsCurrent() && _virtual.Inspect() == version,source),
            Mode == FleetMode.混合 ? Maps : [],token:_stop.Token);
        if (_closed || epoch != _epoch) { await run.DisposeAsync(); return; }
        Run = run;
        _clock.Restart();
        Status = "已启动，真实发送关闭。混合模式请逐向授权。";
    }

    private LinkageRun Running() => Active ? Run! : throw new InvalidOperationException("请先启动");
    private Point Point() => Selected?.Point ?? throw new InvalidOperationException("请选择通信对象");

    private async Task Submit(bool read)
    {
        var r = Running();
        var p = Point();
        decimal? n = read ? null : p.Port is { } port ? Profiles.Spec(port.Channel).Parse(Value).Number :
            decimal.Parse(Value,NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture);
        if (p.Key.Physical && !Confirm($"确认本次隔离替身操作？\n{p.Label}\n{(read ? "读取" : Value)}")) return;
        Status = r.Request(p.Key,n,p.Key.Physical) ? "已提交，请核对记录。" : r.Reason;
        await r.FlushAsync();
    }

    public void Pulse()
    {
        if (Active) Begin(async () =>
        {
            var r = Running();
            int delta = (int)Math.Clamp(_clock.ElapsedMilliseconds-r.Elapsed,0,86400000);
            r.Advance(delta);
            if (r.Pending > 0) await r.FlushAsync();
            if (!Active) Status = r.Reason;
        });
    }

    private void Refresh()
    {
        // 时钟空转时保留选择、滚动和编辑位置，不反复复制整个目录与历史。
        if (Active && _displayed == Run!.Run && ReferenceEquals(_last,Run.Last))
        {
            Notify(nameof(Meter));
            Notify(nameof(Permission));
            return;
        }
        var key = Selected?.Point.Key;
        var map = Mapping;
        Rows = [.. Points.Select(p => new PointRow(p,Run?.State(p.Key) ?? new()))];
        if (_displayed != Run?.Run)
        {
            _displayed = Run?.Run;
            _last = null;
            Entries = [];
        }
        var last = Run?.Recent(500);
        if (last is { Length: > 0 } && last[^1] != _last)
        {
            _last = last[^1];
            Entries = [.. last.Reverse().Take(500)];
            _group.ShowLinkRows([.. Entries.Select(x => x.Summary)]);
        }
        Notify("");
        Selected = Rows.FirstOrDefault(x => x.Point.Key == key) ?? Rows.FirstOrDefault();
        Mapping = map;
    }

    private void Halt(string reason)
    {
        ++_epoch;
        _clock.Stop();
        if (Run != null) _release = Run.DisposeAsync().AsTask();
        Status = reason;
        Refresh();
    }

    public void Dispose()
    {
        _closed = true;
        _stop.Cancel();
        Halt("窗口已关闭");
        _stop.Dispose();
    }
}
