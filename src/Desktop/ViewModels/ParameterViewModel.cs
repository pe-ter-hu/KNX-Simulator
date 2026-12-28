using Knx.Application;
using Knx.Projects;

namespace Knx.ViewModels;

public sealed partial class EngineeringViewModel
{
    public ParameterViewModel Parameters(string folder) => new(_editor,SelectedNode,folder,() =>
    {
        Refresh(Selected?.Id);
        Status = Header+" "+_editor.OriginWarning;
        Notify("");
        _refresh();
    });
}

public sealed record ParameterRow(ParameterInfo Info,string Value,string Page)
{
    public string Label => $"{Info.Text}    {Value} {Info.Unit}  {(Info.ReadOnly?"只读":"")}";
}
public sealed record ObjectRow(ObjectInfo Info,bool Enabled)
{
    public string Label => $"{Info.Number}   {Info.Text}   {Info.Function}   {(Enabled?"启用":"关闭")}";
}
public sealed record FlagRow(string Name,string Label);
public sealed record RelationRow(Node Group,string Label);

public sealed class ParameterViewModel : Bindable
{
    private readonly ProjectEditor _editor;
    private readonly CheckedProject _project;
    private readonly Node _device;
    private readonly string _folder;
    private readonly Action _refresh;
    private DeviceDraft? _base, _draft;
    private readonly Queue<string> _steps = new();
    public Func<string?> Pick { get; set; } = ()=>null;
    public Func<string,bool> Confirm { get; set; } = _=>false;
    public Task Pending { get; private set; } = Task.CompletedTask;
    public bool Busy { get; private set; }
    public bool Available => !Busy;
    public bool Ready => Available && _draft!=null;
    public bool Modified => !ReferenceEquals(_draft,_base);
    public string Status { get => field; private set => Set(ref field,value); } = "待核实 · 请选择已授权的同版原包";
    public string Report { get => field; private set => Set(ref field,value); } = "";
    public string Header => _project.Label(_device);
    public string Evidence => _draft?.Sheet.Product is {} e
        ? $"{e.Manufacturer}   {e.Key.Hardware} v{e.Key.HardwareVersion}   {e.Key.Product}   {e.Key.Application} v{e.Key.Version}"
        : "仅查看已存原值，未核实前不生效。";
    public string[] Pages { get; private set; } = [];
    private ParameterRow[] _rows = [];
    public string? Page
    {
        get => field;
        set { if (Set(ref field,value)) { Notify(nameof(Rows)); Parameter=Rows.FirstOrDefault(); } }
    }
    public ParameterRow[] Rows => _rows.Where(r=>Page==null || r.Page==Page).ToArray();
    public ParameterRow? Parameter
    {
        get => field;
        set
        {
            if (!Set(ref field,value)) return;
            Notify(nameof(Domain)); Notify(nameof(Choices)); Notify(nameof(HasOptions)); Notify(nameof(CanType)); Notify(nameof(Editable));
            Raw=value?.Value ?? "";
        }
    }
    public bool Editable => Parameter is {Info.ReadOnly:false};
    public bool HasOptions => Parameter?.Info.Domain.Choices.Count>0;
    public bool CanType => Editable && Parameter!.Info.Domain.Choices.Count==0;
    public string Domain => Parameter?.Info is {} p
        ? $"{p.Text}  ·  {p.Domain.Type} / {p.Domain.Bits} bit  ·  {p.Domain.Minimum} ～ {p.Domain.Maximum} {p.Unit}\n当前 {Parameter.Value}   默认 {p.Default}   原定义 {p.Original}   {p.Id}" : "";
    public KeyValuePair<string,string>[] Choices => Parameter?.Info.Domain.Choices
        .OrderBy(v=>long.Parse(v.Key,System.Globalization.CultureInfo.InvariantCulture)).ToArray() ?? [];
    public string Raw { get => field; set => Set(ref field,value ?? ""); } = "";
    public ObjectRow[] Objects { get; private set; } = [];
    public ObjectRow? SelectedObject
    {
        get => field;
        set
        {
            if (!Set(ref field,value)) return;
            Notify(nameof(ObjectText)); Notify(nameof(Flags)); Notify(nameof(Relations));
            Flag=Flags.FirstOrDefault(); Relation=Relations.FirstOrDefault();
        }
    }
    public string ObjectText => SelectedObject?.Info is {} o ?
        $"{o.Name} · {o.Function} · {o.Size} · DPT {(o.Dpt==""?"未声明":o.Dpt)} · 优先级 {o.Priority??"未声明"}\n{o.Definition} → {o.Id}" : "";
    public FlagRow[] Flags => SelectedObject?.Info is {} o && _draft!=null
        ? o.Flags.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new FlagRow(p.Key,
            $"{p.Key}   定义 {p.Value.Definition??"缺失"}   引用 {p.Value.Reference??"继承"}   实例 "+
            (_draft.Overrides.TryGetValue((o.Id,p.Key),out bool enabled)?enabled?"启用":"关闭":"继承")+
            $"   有效 {_draft.Effective(o.Id,p.Key)??"未声明"} {(p.Value.Locked?"锁定":"")}")).ToArray() : [];
    public FlagRow? Flag { get => field; set => Set(ref field,value); }
    public Choice[] Groups { get; }
    public Choice? Group { get; set; }
    public RelationRow[] Relations => _draft==null || SelectedObject==null ? [] :
        _draft.Links.Where(l=>l.Id==SelectedObject.Info.Id).Select((l,i)=>
            new RelationRow(_project.Get(l.Group),$"{i+1} · {_project.Label(_project.Get(l.Group))} · "+
                (_draft.Suspended.Contains(l)?"已停用，须解关联后重建":"手工，发送角色未核实"))).ToArray();
    public RelationRow? Relation { get => field; set => Set(ref field,value); }
    public ActionCommand Load { get; }
    public ActionCommand SetValue { get; }
    public ActionCommand Default { get; }
    public ActionCommand Reset { get; }
    public ActionCommand Enable { get; }
    public ActionCommand Disable { get; }
    public ActionCommand Inherit { get; }
    public ActionCommand Link { get; }
    public ActionCommand Unlink { get; }
    public ActionCommand Cancel { get; }
    public ActionCommand Commit { get; }
    public ActionCommand Clear { get; }

    public ParameterViewModel(ProjectEditor editor,Node device,string folder,Action refresh)
    {
        _editor=editor; _project=editor.Current!; _folder=folder; _device=device; _refresh=refresh;
        Groups=_project.Data.Nodes.Where(n=>n.Kind==Kind.组地址).OrderBy(_project.Address)
            .Select(n=>new Choice(n.Id,_project.Label(n))).ToArray();
        Report=StoredValues();
        Load=new(()=>Pending=Run(false,false),()=>Available);
        Commit=new(()=>Pending=Run(true,false),()=>Ready);
        Clear=new(()=>Pending=Run(true,true),()=>Ready);
        string ObjectId()=>SelectedObject?.Info.Id ?? throw new InvalidOperationException("请选择对象。");
        string ParameterId()=>Parameter?.Info.Id ?? throw new InvalidOperationException("请选择参数。");
        ActionCommand Edit(Func<DeviceDraft,DeviceDraft> action)=>new(()=>
        {
            try
            {
                var next=action(_draft!);
                if (_steps.Count>=32) _steps.Dequeue();
                _steps.Enqueue(next.Change);
                Show(next);
                Status="草稿已更新，尚未写入工程。";
            }
            catch (Exception ex) { Status=ex.Message; }
        },()=>Ready);
        ActionCommand Toggle(bool? value)=>Edit(d=>d.Flag(ObjectId(),
            Flag?.Name ?? throw new InvalidOperationException("请选择标志。"),value));
        Enable=Toggle(true); Disable=Toggle(false); Inherit=Toggle(null);
        SetValue=Edit(d=>d.Set(ParameterId(),Raw));
        Default=Edit(d=>d.Set(ParameterId(),null));
        Reset=Edit(d=>d.ResetValues());
        Link=Edit(d=>d.Associate(ObjectId(),_project.Get(Group?.Id??throw new InvalidOperationException("请选择组地址。")),true));
        Unlink=Edit(d=>d.Associate(ObjectId(),Relation?.Group??throw new InvalidOperationException("请选择已有关系。"),false));
        Cancel=new(()=>{_steps.Clear(); Show(_base!); Status="草稿已取消。";},()=>Ready);
    }

    private string StoredValues()
    {
        if (_project.Data.Configuration(_device.Id) is {} c) return c.Describe();
        var evidence=_project.Data.Links.Where(l=>l.Device==_device.Id).Select(l=>
            $"静态导入 · {l.InstanceId} / {l.Object} → {_project.Label(_project.Get(l.Group))} · {l.Type} · {l.Bits} bit · {l.Digest}");
        return string.Join("\n",evidence.DefaultIfEmpty("无已存实例配置。"));
    }

    private void Show(DeviceDraft draft)
    {
        var id=Parameter?.Info.Id;
        var obj=SelectedObject?.Info.Id;
        var flag=Flag?.Name;
        var page=Page;
        _draft=draft;
        _rows=draft.Layout.Where(i=>i.Kind=="ParameterRefRef").Select(i=>new ParameterRow(draft.Sheet.Parameters[i.Id],
            draft.Value(i.Id),i.Path.IsEmpty?"未分组":string.Join(" › ",i.Path.Select(p=>p.Title+" ["+p.Id+"]")))).ToArray();
        Pages=_rows.Select(r=>r.Page).Distinct().ToArray();
        var active=draft.Layout.Where(i=>i.Kind=="ComObjectRefRef").Select(i=>i.Id).ToHashSet();
        Objects=draft.Sheet.Objects.Values.OrderBy(o=>o.Number).Select(o=>new ObjectRow(o,active.Contains(o.Id))).ToArray();
        Report=string.Join("\n",_steps.Count==0 ? new[]{draft.Change} : _steps.ToArray());
        Notify(nameof(Pages)); Notify(nameof(Objects));
        Page=Pages.Contains(page)?page:Pages.FirstOrDefault();
        Notify(nameof(Rows));
        Parameter=Rows.FirstOrDefault(r=>r.Info.Id==id)??Rows.FirstOrDefault();
        Raw=Parameter?.Value??"";
        SelectedObject=null;
        SelectedObject=Objects.FirstOrDefault(o=>o.Info.Id==obj)??Objects.FirstOrDefault();
        Flag=Flags.FirstOrDefault(f=>f.Name==flag)??Flags.FirstOrDefault();
        Notify(nameof(Evidence)); Notify(nameof(Ready));
    }

    private async Task Run(bool submit,bool clear)
    {
        Busy=true;
        Notify(nameof(Available));
        try
        {
            if (!submit)
            {
                if (Modified && !Confirm("放弃现有草稿并重新选择原包？")) return;
                var path=Pick();
                if (path==null) return;
                _draft=_base=null;
                Report=StoredValues();
                Status="正在核对原包及产品固定版本…";
                var draft=await Task.Run(()=>DeviceDraft.Open(_project,_device,ProductLibrary.Open(_folder),path));
                if (_editor.Current!=_project) throw new InvalidOperationException("工程已过期。");
                _steps.Clear();
                Show(_base=draft);
                Status="已核实原包 · 仅工程配置，不写入设备。";
                return;
            }
            var preview=await Task.Run(()=>clear?_editor.ClearConfiguration(_draft!):_editor.Configure(_draft!));
            var description=preview.Description;
            if (!Confirm(description)) { Status="未确认，工程保持不变。"; return; }
            await Task.Run(()=>_editor.Apply(preview,true));
            _draft=_base=null;
            _refresh();
            Status="已提交至工程内存。关闭此窗口后在工程页保存，首次升级须另行确认。";
            Report=description;
        }
        catch (Exception ex) { Status="未完成，请核对。"+ex.Message; }
        finally
        {
            Busy=false;
            Notify(nameof(Available)); Notify(nameof(Ready)); Notify(nameof(Evidence));
            Load.Refresh(); Commit.Refresh(); Clear.Refresh();
            foreach (var c in new[]{SetValue,Default,Reset,Enable,Disable,Inherit,Link,Unlink,Cancel}) c.Refresh();
        }
    }
}
