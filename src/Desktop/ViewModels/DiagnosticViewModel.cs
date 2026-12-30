using Knx.Application;

namespace Knx.ViewModels;

public sealed partial class EngineeringViewModel
{
    internal void AddressChanged(Guid id)
    {
        Refresh(id);
        Notify("");
        _refresh();
    }
}

public sealed partial class ShellViewModel
{
    public DiagnosticViewModel Diagnostics(string products, string journal)
    {
        if (!Manager.IsDevice) throw new InvalidOperationException("请先选择工程设备。");
        var id = Manager.Selected!.Id;
        var session = _workspace.Current;
        return new(Projects.Editor,id,products,journal,() => Manager.IsDevice && Manager.Selected?.Id == id &&
            !_closed && !_busy && _live == null && _replay == null && !Exclusive && ReferenceEquals(session,_workspace.Current),()=>Manager.AddressChanged(id));
    }
}

public sealed class DiagnosticViewModel : Bindable
{
    private readonly Func<LabCase,DiagnosticLab> _open;
    private DiagnosticLab _lab;
    private CancellationTokenSource? _cancel;
    private long _revision;
    public Func<string,bool> Confirm { get; set; } = _ => false;
    public Func<string,bool> ConfirmLocal { get; set; } = _ => false;
    public Func<string?> Pick { get; set; } = () => null;
    public Task Pending { get; private set; } = Task.CompletedTask;
    public DiagnosticPort[] Ports => Enum.GetValues<DiagnosticPort>();
    public LabCase[] Cases => Enum.GetValues<LabCase>();
    public string Target => _lab.Review.Target;
    public string Report => _lab.Report;
    public bool Ready => _cancel == null;
    public bool Busy => !Ready;
    public string Capability => Port == DiagnosticPort.本机模拟 ?
        "本机模拟 · 接口末段 254 · 仅演练目标 SIM-01 · 禁止用于现场判断" : AddressReview.Restriction(Port);
    public string Status { get => field; private set => Set(ref field,value); } = "未执行";
    public int Percent { get => field; private set => Set(ref field,value); }
    public DiagnosticPort Port
    {
        get => field;
        set { if (Set(ref field,value)) { Invalidate(); Notify(nameof(Capability)); } }
    }
    public LabCase Scenario
    {
        get => _lab.Scenario;
        set
        {
            if (!Ready || value == Scenario) return;
            try
            {
                if (_lab.NeedsRecovery) throw new InvalidOperationException("有未结案写入，请先核对。");
                _lab = _open(value);
                Invalidate();
                Status = "已切换模拟样本，重新识别后方可演练写入。";
                Notify(nameof(Report));
            }
            catch (Exception ex) { Status = ex.Message; }
            Notify();
        }
    }
    public string Start { get => field; set { if (Set(ref field,value)) Invalidate(); } } = "";
    public string End { get => field; set { if (Set(ref field,value)) Invalidate(); } } = "";
    public string NewAddress { get => field; set { if (Set(ref field,value)) Invalidate(); } } = "";
    public string Serial { get => field; set { if (Set(ref field,value)) Invalidate(); } } = "";
    public bool Authorized { get => field; set { if (Set(ref field,value)) _revision++; } }
    public string ManualAddress { get => field; set { if (Set(ref field,value)) Invalidate(); } } = "";
    public ActionCommand EditLocal { get; }
    public ActionCommand Probe { get; }
    public ActionCommand Scan { get; }
    public ActionCommand Identify { get; }
    public ActionCommand Write { get; }
    public ActionCommand Recover { get; }
    public ActionCommand Cancel { get; }
    public ActionCommand Export { get; }

    public ManagementInspection Inspection { get; }
    public DiagnosticViewModel(ProjectEditor editor, Guid device, string products, string journal, Func<bool> allowed, Action? addressChanged=null)
    {
        Inspection=new(editor,device,products,allowed);
        _open = scenario => new(editor,device,products,journal,allowed,scenario);
        _lab = _open(LabCase.单设备);
        Start = End = _lab.Review.Original;
        Status = _lab.State.ToString();
        ActionCommand Operation(DiagnosticStep step) => new(() => Pending = RunAsync(step), () => Ready);
        EditLocal = new(() =>
        {
            try
            {
                Invalidate();
                if (!allowed() || _lab.NeedsRecovery) throw new InvalidOperationException("请先核实工作区和未决记录。");
                long revision=_revision;
                var change=new LocalAddressChange(editor,_lab.Review,ManualAddress);
                if (!change.Apply(ConfirmLocal(change.Preview) && revision==_revision && allowed() && !_lab.NeedsRecovery))
                {
                    Status="未确认，工程保持不变。";
                    return;
                }
                addressChanged?.Invoke();
                Status="仅本地工程已更新，尚未保存。记录仍属原快照，请重新打开诊断窗口。";
            }
            catch(Exception ex) { Status=ex.Message; }
        },()=>Ready);
        Probe = Operation(DiagnosticStep.在线检查);
        Scan = Operation(DiagnosticStep.线路扫描);
        Identify = Operation(DiagnosticStep.编程模式);
        Write = Operation(DiagnosticStep.写入模拟地址);
        Recover = Operation(DiagnosticStep.恢复核对);
        Cancel = new(() => _cancel?.Cancel(),() => Busy);
        Export = new(() =>
        {
            try
            {
                if (Pick() is not {} path) return;
                _lab.Export(path);
                Status = "模拟报告已另存到 "+path;
            }
            catch (Exception ex) { Status = "导出失败，已有文件不变。"+ex.Message; }
        },() => Ready);
    }

    private void Invalidate()
    {
        _revision++;
        Authorized = false;
        _cancel?.Cancel();
    }

    private void Refresh()
    {
        Notify(nameof(Busy));
        Notify(nameof(Ready));
        Notify(nameof(Report));
        foreach (var command in new[]{Probe,Scan,Identify,Write,Recover,Cancel,Export,EditLocal}) command.Refresh();
    }

    private async Task RunAsync(DiagnosticStep step)
    {
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        long revision = _revision;
        try
        {
            var request = new DiagnosticRequest(step,Port,Start,End,NewAddress,Serial,Authorized);
            Status = "待确认 · "+step;
            Percent = 0;
            Refresh();
            var result = await _lab.RunAsync(request, text =>
            {
                bool ok = Confirm(text) && revision == _revision;
                if (ok) Status = "执行中 · "+step;
                return ok;
            },cancel.Token,(done,total) => Percent = done*100/total);
            if (result is DiagnosticState.已响应 or DiagnosticState.未响应 or DiagnosticState.回读确认成功)
                Percent = 100;
            Status = _lab.LastResult;
        }
        catch (Exception ex) { Status = "操作中断，核对记录后再继续。"+ex.Message; }
        finally
        {
            _cancel = null;
            Authorized = false;
            Refresh();
        }
    }
}
