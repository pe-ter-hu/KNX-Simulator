using Knx.Application;
using Knx.Projects;

namespace Knx.ViewModels;

public sealed partial class ShellViewModel
{
    public ProgrammingViewModel Programming(string products,string root)
    {
        bool Allowed()=>ShowOffline && !SelectingLive && !_busy && !_closed;
        if (!Allowed() || !Manager.IsDevice) throw new InvalidOperationException("请切回离线并选择工程设备。");
        return new(new ProgrammingQueue(_workspace,products,root,Allowed),_workspace.Projects.Editor.Current!,Manager.Selected!.Id);
    }
}

public sealed class ProgrammingViewModel : Bindable, IDisposable
{
    private readonly ProgrammingQueue _queue;
    private ProgrammingPlan? _plan;
    private CancellationTokenSource? _stop;
    private readonly List<string> _results=[];
    public Choice[] Devices { get; }
    public Choice Device { get => field; set { if(value!=null && Set(ref field,value)) Reset(); } }
    public ProgramScope[] Scopes { get; }=Enum.GetValues<ProgramScope>();
    public ProgramTrial[] Trials { get; }=Enum.GetValues<ProgramTrial>();
    public ProgramScope Scope { get=>field; set { if(Set(ref field,value)) Reset(); } }
    public ProgramTrial Trial { get=>field; set { if(Set(ref field,value)) Reset(); } }
    public Func<string?> Pick { get; set; }=()=>null;
    public Func<string?> Save { get; set; }=()=>null;
    public Func<string,bool> Confirm { get; set; }=_=>false;
    public Task Pending { get; private set; }=Task.CompletedTask;
    public bool Busy { get; private set; }
    public bool Available=>!Busy;
    public bool Ready=>Available && _plan!=null;
    public bool Queued=>Available && _queue.Count>0;
    public bool CanExport=>Available && _results.Count!=0;
    public string[] Waiting=>_queue.Waiting.Select(p=>$"{p.Target.Address} · {p.Scope} · {p.Trial}\n"+
        $"{p.Target.OrderNumber} · {p.Target.Product.Application} v{p.Target.Product.Version} · {p.TaskId.ToString("N")[..8]}").ToArray();
    public string Status { get=>field; private set=>Set(ref field,value); }="请选择与固定版本一致的授权产品包。";
    public string Report { get=>field; private set=>Set(ref field,value); }="";
    public int Percent { get=>field; private set=>Set(ref field,value); }
    public ActionCommand Preview { get; }
    public ActionCommand Authorize { get; }
    public ActionCommand Run { get; }
    public ActionCommand Cancel { get; }
    public ActionCommand Export { get; }

    public ProgrammingViewModel(ProgrammingQueue queue,CheckedProject snapshot,Guid selected)
    {
        _queue=queue;
        Devices=snapshot.Data.Nodes.Where(n=>n.Kind==Kind.设备).Select(n=>
        {
            int address=snapshot.Address(n);
            return new Choice(n.Id,$"{address>>12}.{address>>8&15}.{address&255}  ·  {n.Name}  ·  {n.Id.ToString("N")[..8]}");
        }).ToArray();
        Device=Devices.Single(d=>d.Id==selected);
        Preview=new(()=>Start(Inspect));
        Authorize=new(()=>Start(Enqueue));
        Run=new(()=>Start(Execute));
        Cancel=new(()=>
        {
            _stop?.Cancel();
            var cancelled=_queue.CancelWaiting();
            _results.AddRange(cancelled.Select(item=>item.Report));
            Reset();
            Status="已撤销预览和等待项。执行中的任务按交付状态判定。";
            if (cancelled.Length!=0) Report=cancelled[^1].Report;
            Notify("");
        });
        Export=new(()=>
        {
            try
            {
                if (!CanExport || Save() is not {} path) return;
                ProgramOutcome.ExportReports(path,_results);
                Status="已导出本窗口执行记录 · "+path;
            }
            catch(Exception e) { Status=e.Message; }
        });
    }

    private void Reset()
    {
        _plan=null;
        Percent=0;
        Report="";
        Status="请先核对同版原包。未决任务仅允许只读恢复。";
        Notify(nameof(Ready));
    }

    private void Start(Func<CancellationToken,Task> work)
    {
        if (!Busy) Pending=RunAsync(work);
    }

    private async Task RunAsync(Func<CancellationToken,Task> work)
    {
        using var stop=new CancellationTokenSource();
        _stop=stop;
        Busy=true;
        Notify("");
        try { await work(stop.Token); }
        catch(Exception ex) { _plan=null; Status=ex.Message; }
        finally { Busy=false; _stop=null; Notify(""); }
    }

    private async Task Inspect(CancellationToken token)
    {
        Reset();
        if (Pick() is not {} file) return;
        var id=Device.Id;
        var scope=Scope;
        var trial=Trial;
        ProgrammingPlan plan;
        try { plan=await Task.Run(()=>_queue.Preview(id,file,[_queue.Fixture(id)],scope,trial),token); }
        catch(Exception ex) when (ex is not OperationCanceledException)
        {
            Report=$"{DateTimeOffset.UtcNow:O} · 离线 · 预检拒绝 · {scope} · {Device.Label} · {id}\n"+
                $"本次预览未授权、未交付。请保留原始材料。\n{ex.Message}";
            _results.Add(Report);
            throw;
        }
        token.ThrowIfCancellationRequested();
        _plan=plan;
        Report=plan.Preview;
        Status="预检通过 · 请核实目标和差异。许可自预览起 60 秒有效。";
    }

    private async Task Enqueue(CancellationToken token)
    {
        if (_plan is not {} plan) return;
        _plan=null;
        bool approved=Confirm(plan.Preview);
        await Task.Run(()=>_queue.Authorize(plan,approved,token),token);
        token.ThrowIfCancellationRequested();
        Status="已授权 · 等待手动执行。关闭窗口将撤销等待项。";
    }

    private async Task Execute(CancellationToken token)
    {
        Reset();
        var progress=new Progress<ProgramProgress>(p=>
        {
            if (!Busy || _stop?.Token!=token) return;
            Status=$"{p.Stage} · {p.Detail}";
            Percent=p.Percent;
        });
        while(_queue.Count!=0 && !token.IsCancellationRequested)
        {
            var result=await _queue.RunNextAsync(token,((IProgress<ProgramProgress>)progress).Report);
            _results.Add(result.Report);
            Report=result.Report;
            Percent=result.Stage==ProgramStage.最终成功 ? 100 : 0;
            Status=$"{result.Stage} · 离线演练 · 已记录 {_results.Count} 项"+(result.Pending?" · 保留未决，禁止重发":"");
            Notify(nameof(Waiting));
            if (result.Stage!=ProgramStage.最终成功) break;
        }
    }

    public void Dispose() => _queue.Dispose();
}
