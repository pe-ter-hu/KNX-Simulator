using Knx.Application;
using Knx.Core.Contracts;

namespace Knx.ViewModels;

public sealed partial class ShellViewModel
{
    public SessionObservationViewModel Observation()
    {
        if(_live==null || _replay!=null || _closed || _busy || Exclusive || !Manager.IsDevice)
            throw new InvalidOperationException("请先建立普通链路会话并选中工程设备。回放及独占不可用。");
        var id=Manager.Selected!.Id;
        var live=_live;
        return new(live,id,()=>ReferenceEquals(live,_live) && !_busy && !_closed && Manager.Selected?.Id==id);
    }
}

public sealed class SessionObservationViewModel : Bindable
{
    private readonly Func<bool> _current;
    private readonly OnlineWorkspace _live;
    private readonly Guid _device;
    private CancellationTokenSource? _source;
    private long _revision;
    public string Target { get; }
    public SessionQuery[] Queries=>Enum.GetValues<SessionQuery>();
    public SessionQuery Query { get=>field; set { if(Set(ref field,value)) Reset(); } }
    public string Local { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string End { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string Serial { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string Detail { get=>field; private set=>Set(ref field,value); }="";
    public string Report { get=>field; private set=>Set(ref field,value); }="";
    public string Status { get=>field; private set=>Set(ref field,value); }="";
    public Func<string,bool> Confirm { get;set; }=_=>false;
    public Func<string?> Pick { get;set; }=()=>null;
    public bool Editable=>_source==null;
    public Task Pending { get;private set; }=Task.CompletedTask;
    public ActionCommand Observe { get; }
    public ActionCommand Cancel { get; }
    public ActionCommand Export { get; }

    public SessionObservationViewModel(OnlineWorkspace live,Guid device,Func<bool> allowed)
    {
        _live=live; _device=device;
        var session=live.Current;
        if(session?.Capabilities.Management is not {Source:ManagementSource.未核实} profile)
            throw new InvalidOperationException("当前接口未提供被动观察上下文。");
        var project=live.Projects.Editor.Current ?? throw new InvalidOperationException("没有打开的工程。");
        _current=()=>allowed() && ReferenceEquals(session,live.Current) && ReferenceEquals(project,live.Projects.Editor.Current);
        var review=new AddressReview(project,device,null);
        End=review.Original;
        Local=profile.LocalAddress==0?"":Frame.Individual(profile.LocalAddress);
        Target=$"{project.Data.Name} · {project.PathOf(review.Device)} · {End}\n{profile.Interface} · {session.SessionId}";
        Observe=new(()=>Pending=Run(),()=>Editable);
        Cancel=new(()=>_source?.Cancel(),()=>!Editable);
        Export=new(Save,()=>Editable && Report!="");
        Reset();
    }

    private void Reset()
    {
        _revision++;
        _source?.Cancel();
        Detail="";
        Report="";
        Status="等待预览 · 无自动操作";
        Export?.Refresh();
    }

    private void Refresh()
    {
        Notify(nameof(Editable));
        Observe.Refresh(); Cancel.Refresh(); Export.Refresh();
    }

    private async Task Run()
    {
        Reset();
        long revision=_revision;
        using var source=new CancellationTokenSource();
        _source=source;
        Refresh();
        try
        {
            if(!_current()) throw new InvalidOperationException("工程、目标或会话变化，请重新打开。");
            var plan=_live.PreviewRead(_device,Query,End,Local,Serial);
            bool confirmed=Confirm(plan.Preview);
            if(!_current() || revision!=_revision) throw new InvalidOperationException("预览失效。");
            Status="观察中 · 3 秒";
            var result=await _live.ExecuteReadAsync(plan,confirmed,source.Token);
            if(revision!=_revision) return;
            Report=result.Evidence;
            if(result.State is DiagnosticState.请求被拒绝 or DiagnosticState.通信异常)
                Detail=result.Evidence.Split('\n',StringSplitOptions.RemoveEmptyEntries).LastOrDefault()??"";
            Status=_current()?result.State.ToString():"上下文变化，仅保留原会话记录。";
        }
        catch(Exception ex) { Status="未完成 · "+ex.Message; }
        finally { _source=null; Refresh(); }
    }

    private void Save()
    {
        try
        {
            string report=Report;
            if(Pick() is not {} path || Report!=report) return;
            if(!Path.GetExtension(path).Equals(".txt",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("仅支持新建 TXT 文件。");
            using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            file.Write(System.Text.Encoding.UTF8.GetBytes(report));
            file.Flush(true);
            Status="已导出当前观察报告。";
        }
        catch(Exception ex) { Status="导出失败 · "+ex.Message; }
    }
}
