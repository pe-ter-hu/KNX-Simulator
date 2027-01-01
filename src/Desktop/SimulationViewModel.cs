using System.Globalization;
using System.IO;
using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

namespace Knx.Desktop;

// 宿主侧装配。模拟器仅拿到不可变的工程投影和通过校验的配置。
public sealed class PortDraft(Port source)
{
    public Port Port => source;
    public bool Output => !source.Writable;
    public string Name { get; set; } = source.Name;
    public string Group { get; set; } = source.Group;
    public bool FromProject { get; set; } = source.ProjectGroup != null;
    public string Initial { get; set; } = source.Initial.ToString(CultureInfo.InvariantCulture);

    public Port Build(ProjectView? project)
    {
        Guid? reference = null;
        if (FromProject)
        {
            var group = project?.Groups.Values.SingleOrDefault(g => g.Address == Group && g.Dpt == source.Dpt)
                ?? throw new InvalidDataException($"工程中没有 DPT 相同的组地址 {Group}。");
            if (source.ProjectGroup is Guid old && group.Id != old)
                throw new InvalidDataException("工程对象已更换。请先明确解除引用并应用。");
            reference = group.Id;
        }
        return source with { Name = Name, Group = Group, ProjectGroup = reference,
            Initial = Profiles.Spec(source.Channel).Parse(Initial).Number };
    }
}

public sealed class DeviceDraftView(Device source)
{
    public string Name { get; set; } = source.Name;
    public string Address { get; set; } = source.Address;
    public bool Enabled { get; set; } = source.Enabled;
    public string Delay { get; set; } = source.DelayMs.ToString();
    public string Timeout { get; set; } = source.TimeoutMs.ToString();
    public string Fade { get; set; } = source.FadeMs.ToString();
    public string Period { get; set; } = source.PeriodMs.ToString();
    public string Step { get; set; } = source.Step.ToString(CultureInfo.InvariantCulture);
    public bool Changes { get; set; } = source.ReportChanges;
    public Failure Fault { get; set; } = source.Fault;
    public bool Light => Profiles.IsLight(source.Kind);
    public bool Sensor => Profiles.IsSensor(source.Kind);
    public PortDraft[] Ports { get; } = [.. source.Ports.Select(p => new PortDraft(p))];
    public Device Build(ProjectView? view) => source with
    {
        Name = Name, Address = Address, Enabled = Enabled, Fault = Fault, ReportChanges = Changes,
        DelayMs = int.Parse(Delay), TimeoutMs = int.Parse(Timeout), FadeMs = int.Parse(Fade),
        PeriodMs = int.Parse(Period), Step = decimal.Parse(Step,
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
        Ports = [.. Ports.Select(p => p.Build(view))]
    };
}

public sealed class SimulationViewModel : Bindable, IDisposable
{
    private readonly Func<ReadOnlyContext> _read;
    private readonly GroupEvents _monitor;
    private readonly ConfigurationStore _store;
    private Configuration _config = Configuration.Empty;
    private ReadOnlyContext? _context;
    private Simulator? _run;
    private bool _disposed, _dirty;
    public bool Busy { get; private set; }
    public bool Active => _run != null;
    public bool Ready => !Active && !Busy;
    public bool Running => _run?.Mode == RunState.运行;
    public bool Paused => _run?.Mode == RunState.暂停;
    public bool Editing => Draft != null;
    public bool Browse => !Editing && !Busy;
    public bool CanOperate => Running && Selected?.Enabled == true;
    public bool CanEdit => Browse && Selected != null;
    public bool CanStart => Ready && !Editing && Devices.Any(d => d.Enabled);
    public bool Manual { get => field; set => Set(ref field, value); } = true;
    public DeviceKind[] Kinds { get; } = Enum.GetValues<DeviceKind>();
    public Failure[] Faults { get; } = Enum.GetValues<Failure>();
    public DeviceKind NewKind { get; set; }
    public Failure RuntimeFault { get => field; set => Set(ref field, value); }
    public IReadOnlyList<Device> Devices { get; private set; } = [];
    public Device? Selected
    {
        get => field;
        set
        {
            if (!Set(ref field, value)) return;
            Point = value?.Ports.FirstOrDefault();
            RuntimeFault = value is { Enabled: true } && _run != null ? _run.Fault(value.Id) : value?.Fault ?? Failure.正常;
            Notify(nameof(CanOperate));
            Notify(nameof(CanEdit));
            Notify(nameof(Summary));
        }
    }
    public Port? Point
    {
        get => field;
        set { if (Set(ref field, value)) Notify(nameof(Prompt)); }
    }
    public string Prompt => Point == null ? "" : $"{Point.Capability}  ·  {Point.Hint}";
    public string Input { get; set; } = "1";
    public string Milliseconds { get; set; } = "1000";
    public DeviceDraftView? Draft { get; private set; }
    public string Status { get => field; private set => Set(ref field, value); } = "添加设备后，编辑对象绑定和初始值。";
    public string Clock => _run == null ? "已停止" :
        $"{_run.Mode}  ·  +{_run.ElapsedMs} ms  ·  排队 {_run.Scheduled}  ·  拦截 {_run.Loops}  ·  取消 {_run.Cancelled}";
    public string Context => (_config.Project is { } p ? $"工程 {p.Id:N} · r{p.Revision}" : "独立配置") +
        (_dirty ? "  ·  未保存" : "");
    public string Summary => Selected is not { } d ? "未选择设备" :
        $"{d.Kind}   {d.Id:N}   ·   {(d.Enabled ? "启用" : "停用")}   ·   延时 {d.DelayMs} ms   ·   过渡 {d.FadeMs} ms\n" +
        (d.Enabled && _run != null ? $"当前故障 {_run.Fault(d.Id)}   " + string.Join("    ",
            d.Ports.Where(p => !p.Writable).Select(p => $"{p.Channel}  {_run.State(p.Id)}")) : "启动模拟后可查看当前状态。");

    public Func<string, bool> Confirm { get; set; } = _ => false;
    public Task Pending { get; private set; } = Task.CompletedTask;
    public ActionCommand Add { get; }
    public ActionCommand Edit { get; }
    public ActionCommand Copy { get; }
    public ActionCommand Delete { get; }
    public ActionCommand Apply { get; }
    public ActionCommand Cancel { get; }
    public ActionCommand Start { get; }
    public ActionCommand Stop { get; }
    public ActionCommand Pause { get; }
    public ActionCommand Resume { get; }
    public ActionCommand Advance { get; }
    public ActionCommand Send { get; }
    public ActionCommand GroupWrite { get; }
    public ActionCommand Read { get; }
    public ActionCommand ChangeFault { get; }
    public ActionCommand Save { get; }
    public ActionCommand Open { get; }
    public ActionCommand Recover { get; }

    public SimulationViewModel(Func<ReadOnlyContext> read, GroupEvents monitor, ConfigurationStore store)
    {
        (_read, _monitor, _store) = (read, monitor, store);
        ActionCommand Command(Action action) => new(() => Guard(action), () => !_disposed && !Busy);
        Add = Command(() => Create(false));
        Copy = Command(() => Create(true));
        Edit = Command(() =>
        {
            if (Selected == null) return;
            End();
            Draft = new(Selected);
            Status = "编辑草稿。修改后应用，旧运行已停止。";
        });
        Apply = Command(() =>
        {
            var view = _read().Project;
            var item = Draft!.Build(view);
            Install(WithReferences(_config.Replace(item), view), item.Id, true);
            Status = "设备配置已应用，启动后按初始值运行。";
        });
        Cancel = Command(() => { Draft = null; Status = "已取消编辑。"; });
        Delete = Command(() =>
        {
            if (Selected == null || !Confirm($"删除 {Selected.Name} 并停止当前模拟？")) return;
            var candidate = _config.Remove(Selected.Id);
            Install(WithReferences(candidate, _read().Project), null, true);
            Status = "设备已删除，原调度已清空。";
        });
        Start = Command(() =>
        {
            if (!CanStart) throw new InvalidOperationException("请先应用草稿并启用设备。");
            _context = _read();
            _run = new(_config, _context.Project);
            _monitor.Attach(_run.Run, _config.Project);
            if (Selected is { Enabled: true } d) RuntimeFault = _run.Fault(d.Id);
            Status = "纯模拟运行，虚拟事件可在群组监视器展开查看。";
        });
        Stop = Command(() => { End(); Status = "已停止，未执行的响应和过渡已取消。"; });
        Pause = Command(() => { Session().Pause(); Status = "已暂停，模拟时钟冻结。"; });
        Resume = Command(() => { Session().Resume(); Status = "已恢复。"; });
        Advance = Command(() => Session().Advance(int.Parse(Milliseconds)));
        Send = Command(() => Submit(false, false));
        Read = Command(() => Submit(true, false));
        GroupWrite = Command(() => Submit(false, true));
        ChangeFault = Command(() => Session().SetFault(Selected!.Id, RuntimeFault));
        Save = Command(() => Pending = FileAsync(true, false));
        Open = Command(() => Pending = FileAsync(false, false));
        Recover = Command(() => Pending = FileAsync(false, true));
    }

    private Simulator Session()
    {
        if (_run == null) throw new InvalidOperationException("请先启动模拟。");
        if (_context?.IsCurrent() != true)
        {
            End();
            throw new InvalidOperationException("工程变化，已停止并丢弃待处理事件。");
        }
        return _run;
    }

    private void Submit(bool read, bool group)
    {
        var point = Point ?? throw new InvalidOperationException("请选择通信对象。");
        if (group) Session().WriteGroup(point.Group, point.Dpt, Profiles.Spec(point.Channel).Parse(Input));
        else Session().Submit(point.Id, point.Dpt, read ? null : Profiles.Spec(point.Channel).Parse(Input));
        Status = "已接收模拟请求，处理结果与反馈见群组页。";
    }

    private static Configuration WithReferences(Configuration config, ProjectView? view) =>
        config with { Project = config.Devices.Any(d => d.Ports.Any(p => p.ProjectGroup != null))
            ? config.Project ?? view?.Version : null };

    private void Create(bool copy)
    {
        var index = Enumerable.Range(1, 4095).First(n => Devices.All(d => d.Address != Address(n)));
        static string Address(int i) => $"15.{(i - 1) / 255}.{1 + (i - 1) % 255}";
        var kind = copy ? Selected!.Kind : NewKind;
        var name = Enumerable.Range(1, 9999).Select(i => $"{kind} {i}").First(n => Devices.All(d => d.Name != n));
        var item = copy ? Selected!.Copy(name, Address(index)) : Profiles.Create(kind, name, Address(index));
        Install(_config.Add(item), item.Id, true);
        Status = copy ? "已复制并重建身份。请重新绑定组地址。" : "已添加，可直接启动或编辑对象。";
    }

    private void Install(Configuration candidate, Guid? selection, bool dirty)
    {
        candidate.Validate(_read().Project);
        End();
        Draft = null;
        _config = candidate;
        Devices = candidate.Devices;
        _dirty = dirty;
        var next = candidate.Devices.FirstOrDefault(d => d.Id == selection) ?? candidate.Devices.FirstOrDefault();
        Notify(nameof(Devices));
        Selected = next;
    }

    private async Task FileAsync(bool save, bool backup)
    {
        if (!Ready || Editing || (!save && _dirty && !Confirm("放弃未保存的虚拟设备配置并打开文件？"))) return;
        Busy = true;
        try
        {
            Notify("");
            var context = _read();
            if (save)
            {
                var snapshot = _config;
                await Task.Run(() => _store.Save(snapshot, context.Project));
                _dirty = false;
                Status = "已保存至 VirtualDevices / devices.knxsim。";
            }
            else
            {
                var candidate = await Task.Run(() => _store.Open(context.Project, backup));
                if (_disposed || !context.IsCurrent()) throw new InvalidOperationException("工程变化，未替换配置。");
                Install(candidate, null, backup);
                Status = backup ? "已读取备份，确认后再保存。" : "已打开配置，尚未启动。";
            }
        }
        catch (Exception ex) { Status = $"文件操作失败，保留当前配置。{ex.Message}"; }
        finally { Busy = false; Notify(""); }
    }

    private void Flush()
    {
        if (_run == null) return;
        IBusinessEvents source = Session();
        if (source.Pending == 0) return;
        var batch = new List<BusinessEvent>();
        while (source.TryRead(out var e)) batch.Add(e!);
        try { _monitor.Append(batch); }
        catch { End(); throw; }
    }

    private void Guard(Action action, bool tick = false)
    {
        try
        {
            action();
            Flush();
        }
        catch (Exception ex)
        {
            bool stop = _run?.Mode == RunState.故障 || ex is not (InvalidDataException or FormatException or OverflowException or ArgumentException);
            long lost = _run?.Lost ?? 0;
            if (stop) End();
            Status = ex.Message + (lost > 0 ? $" 丢弃 {lost} 条。" : "");
        }
        if (tick && Active) { Notify(nameof(Clock)); Notify(nameof(Summary)); }
        else Notify("");
    }

    public void Pulse()
    {
        if (_run == null || _disposed) return;
        Guard(() =>
        {
            var session = Session();
            if (!Manual && Running) session.Advance(100);
        }, true);
    }

    private void End()
    {
        var run = _run;
        _run = null;
        _context = null;
        if (run == null) return;
        run.Dispose();
        _monitor.Detach(run.Run);
    }

    public bool AllowClose() => !Busy && (!_dirty && !Editing || Confirm("放弃未保存的虚拟配置并关闭模拟？"));
    public void Dispose() { _disposed = true; End(); }
}
