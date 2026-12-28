using Knx.Application;
using Knx.Projects;
using System.Globalization;

namespace Knx.ViewModels;

public sealed class Choice(Guid id, string label)
{
    public Guid Id => id;
    public string Label => label;
}

public sealed partial class EngineeringViewModel : Bindable
{
    private readonly ProjectEditor _editor;
    public ProductViewModel Products(string folder) => new(_editor,folder,IsDevice ? Selected!.Id : null);
    private readonly Action _refresh;
    private Node? _draft;
    private CheckedProject? _displayed;
    private Node SelectedNode => _displayed!.Get(Selected!.Id);
    private bool _adding;
    public Func<string, bool> Confirm { get; set; } = _ => false;
    public Func<string, string?> Pick { get; set; } = _ => null;
    public Task Pending { get; private set; } = Task.CompletedTask;
    public bool Busy { get; private set; }
    public bool Editing { get; private set; }
    public bool Available => !Editing && !Busy;
    public bool Active => Available && _editor.Current != null;
    public bool HasSelection => Active && Selected != null;
    public bool IsDevice => HasSelection && _editor.Current!.Get(Selected!.Id).Kind == Kind.设备;
    public bool CanImport => !Busy && _editor.Current == null;
    public bool HasParent => _draft != null && Node.ParentKind(_draft.Kind) != null;
    public bool HasNumber => _draft != null && Node.Limit(_draft.Kind) > 0;
    public bool DeviceFields => _draft?.Kind == Kind.设备;
    public bool GroupFields => _draft?.Kind == Kind.组地址;
    public bool InfoFields => _draft == null;
    public string NumberPrompt => _draft == null ? "" :
        $"本级编号  {(DeviceFields ? 1 : 0)} ～ {Node.Limit(_draft.Kind)}   ·   完整地址随上级计算";
    public string Header => _editor.Current is { Data: var p } ?
        $"{p.Name}   ·   r{p.Revision}   ·   {(_editor.Dirty ? "未保存" : "已保存")}" : "未打开本地工程";
    public string FileStatus => $"{_editor.FileName ?? "无文件"}    |    M6 只读来源  {_editor.SourceName}";
    public string Status { get => field; private set => Set(ref field, value); } = "新建或打开 .knxwork 工程。关闭工程后可切换只读来源。";
    public string Title => _draft == null ? "工程信息" : (_adding ? "新增" : "编辑") + _draft.Kind;
    public Kind[] Kinds { get; } = Enum.GetValues<Kind>();
    public Kind NewKind { get; set; }
    public string ObjectName { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Number { get; set; } = "";
    public string Model { get; set; } = "";
    public string Dpt { get; set; } = "";
    public Choice[] Parents { get; private set; } = [];
    public Choice[] Locations { get; private set; } = [];
    public Choice? Parent { get; set; }
    public Choice? Location { get; set; }
    public Choice[] Rows { get; private set; } = [];
    public Choice? Selected
    {
        get => field;
        set
        {
            if (!Set(ref field, value)) return;
            Notify(nameof(HasSelection));
            Notify(nameof(IsDevice));
            Notify(nameof(Details));
        }
    }
    public string Details => _editor.Current is not { } p ? "工程数据与真实设备分离。" :
        Selected is { } item ? $"{item.Label}\n{item.Id}\n{p.References(item.Id)}" :
        $"{p.Data.Notes}\n{p.Data.Id}\n{p.Data.Nodes.Length} 个对象  ·  {p.Data.Links.Length} 项关联";

    public ActionCommand Create { get; }
    public ActionCommand Open { get; }
    public ActionCommand Save { get; }
    public ActionCommand SaveAs { get; }
    public ActionCommand Recover { get; }
    public ActionCommand Close { get; }
    public ActionCommand Info { get; }
    public ActionCommand Add { get; }
    public ActionCommand Edit { get; }
    public ActionCommand Delete { get; }
    public ActionCommand Match { get; }
    public ActionCommand Detach { get; }
    public ActionCommand Undo { get; }
    public ActionCommand Apply { get; }
    public ActionCommand Cancel { get; }

    public EngineeringViewModel(ProjectEditor editor, Action refresh)
    {
        _editor = editor;
        _refresh = refresh;
        ActionCommand FileAction(string verb) => new(() => Pending = FileAsync(verb), () => Available);
        Import = new(() => Pending = ImportAsync(), () => Available);
        CancelImport = new(() => _import?.Cancel());
        Create = FileAction("新建");
        Open = FileAction("打开");
        Save = FileAction("保存");
        SaveAs = FileAction("另存为");
        Recover = FileAction("恢复");
        Close = FileAction("关闭");
        Info = new(() => Begin(null, false));
        Add = new(() => Begin(new(Guid.NewGuid(), NewKind, "", Number: NewKind == Kind.设备 ? 1 : 0), true));
        Edit = new(() => Begin(SelectedNode, false));
        Delete = new(() => Change(() => editor.Delete(SelectedNode)));
        Match = new(() => Change(() => editor.Match(SelectedNode)));
        Detach = new(() => Change(() => editor.Detach(SelectedNode)));
        Undo = new(() => Change(editor.Undo));
        Apply = new(() => Change(Prepare));
        Cancel = new(() => { Editing = false; Status = "已取消草稿。"; Notify(""); });
    }

    public bool AllowExit() => !Busy && (!Editing && !_editor.Dirty || Confirm("存在未保存的工程或草稿，放弃变更并退出？"));

    private async Task FileAsync(string verb)
    {
        bool save = verb is "保存" or "另存为";
        try
        {
            string? path = null;
            if (verb is "打开" or "恢复" or "另存为" || save && _editor.FileName == null)
            {
                path = Pick(save ? "另存为" : verb);
                if (path == null) return;
            }
            if (!save && _editor.Dirty && !Confirm($"当前工程未保存。放弃修改并{verb}？")) return;
            bool upgrade = save && _editor.NeedsUpgrade;
            if (upgrade && path!=null) { Status="请先在原文件确认升级，再另存。"; return; }
            if (upgrade && !Confirm(_editor.UpgradePreview)) { Status="已取消升级，原件保持不变。"; return; }
            Busy = true;
            Status = $"正在{verb}…";
            Notify("");
            _refresh();
            await Task.Run(() =>
            {
                switch (verb)
                {
                    case "新建": _editor.Create("未命名工程", true); break;
                    case "关闭": _editor.Close(true); break;
                    case "打开": case "恢复": _editor.Open(path!, true, verb == "恢复"); break;
                    default: _editor.Save(path,upgrade); break;
                }
            });
            Refresh(save ? Selected?.Id : null);
            Status = verb switch
            {
                "恢复" => "已恢复为独立副本，请保存到新文件。",
                "打开" when _editor.Dirty => "已备份 v1 原件并迁移至 v2，保存后写入。",
                "新建" => "已新建，请用“工程信息”设置名称和说明。",
                _ => verb + "成功。"
            };
            Status += _editor.OriginWarning;
        }
        catch (Exception e) { Status = $"{verb}失败，保留当前工程。{e.Message}"; }
        finally { Busy = false; Notify(""); _refresh(); }
    }

    private void Refresh(Guid? selected)
    {
        var p = _displayed = _editor.Current;
        Rows = p == null ? [] : p.Data.Nodes.OrderBy(n => n.Kind).ThenBy(p.PathOf).ThenBy(n => n.Number)
            .Select(n => new Choice(n.Id, p.Label(n))).ToArray();
        Notify(nameof(Rows));
        Selected = Rows.FirstOrDefault(r => r.Id == selected);
    }

    private void Begin(Node? node, bool adding)
    {
        var p = _editor.Current!;
        _draft = node;
        _adding = adding;
        ObjectName = node?.Name ?? p.Data.Name;
        Notes = p.Data.Notes;
        Number = node?.Number.ToString(CultureInfo.InvariantCulture) ?? "";
        Model = node?.Model ?? "";
        Dpt = node?.Dpt ?? "";
        var kind = node == null ? null : Node.ParentKind(node.Kind);
        Parents = Rows.Where(r => p.Get(r.Id).Kind == kind).ToArray();
        Notify(nameof(Parents));
        Parent = Parents.FirstOrDefault(r => r.Id == (adding ? Selected?.Id : node?.Parent));
        if (adding && Parents.Length == 1) Parent = Parents[0];
        Locations = [new(Guid.Empty, "未分配"), .. Rows.Where(r => p.Get(r.Id).Kind is Kind.房间 or Kind.空间)];
        Notify(nameof(Locations));
        Location = Locations.FirstOrDefault(r => r.Id == node?.Location) ?? Locations[0];
        Editing = true;
        Status = HasParent && Parent == null ? Parents.Length == 0 ? $"请取消草稿并先建立{kind}。" :
            $"请根据标识选择上级{kind}。" : "草稿尚未应用，确认预览后才更新工程。";
        Notify("");
    }

    private ProjectDraft Prepare()
    {
        if (_draft == null) return _editor.Info(ObjectName.Trim(), Notes.Trim());
        if (HasParent && !Parents.Any(r => ReferenceEquals(r, Parent)))
            throw new InvalidDataException("请选择当前工程的上级对象。");
        if (DeviceFields && !Locations.Any(r => ReferenceEquals(r, Location)))
            throw new InvalidDataException("请选择当前工程的位置。");
        if (!int.TryParse(Number, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            throw new InvalidDataException("编号必须为非负整数。");
        var n = _draft with { Name = ObjectName.Trim(), Parent = Parent?.Id ?? default,
            Number = number, Location = Location?.Id ?? default, Model = Model.Trim(), Dpt = Dpt.Trim() };
        if (!_adding) return _editor.Edit(n);
        return n.Kind == Kind.设备 ? _editor.AddNewDevice(n) : _editor.Add(n);
    }

    private void Change(Func<ProjectDraft> prepare)
    {
        try
        {
            if (!ReferenceEquals(_displayed, _editor.Current) ||
                Selected != null && !Rows.Any(r => ReferenceEquals(r, Selected)))
                throw new InvalidOperationException("选择或工程版本已过期，请刷新后重新选择。");
            var draft = prepare();
            if (!Confirm(draft.Description)) { Status = "未确认，工程保持不变。"; return; }
            _editor.Apply(draft, true);
            var id = draft.AddedDevice != Guid.Empty ? draft.AddedDevice : Editing ? _draft?.Id : Selected?.Id;
            Editing = false;
            Refresh(id);
            Status = draft.Description.Split('\n')[0] + "。已更新后续记录的工程索引。";
            Notify("");
            _refresh();
        }
        catch (Exception e) { Status = e.Message; }
    }
}
