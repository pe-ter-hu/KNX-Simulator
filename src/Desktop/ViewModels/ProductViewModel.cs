using Knx.Application;
using Knx.Projects;

namespace Knx.ViewModels;

public sealed class ProductViewModel : Bindable
{
    private ProductLibrary? _library;
    private readonly ProjectEditor _editor;
    private readonly CheckedProject? _project;
    private readonly string _folder;
    private CancellationTokenSource? _job;
    private const string All = "全部";
    public Func<string,string?> Pick { get; set; } = _ => null;
    public Func<string,bool> Confirm { get; set; } = _ => false;
    public Task Pending { get; private set; } = Task.CompletedTask;
    public bool Busy => _job != null;
    public bool Available => !Busy;
    public int Progress { get => field; private set => Set(ref field,value); }
    public string Report { get => field; private set => Set(ref field,value); } = "";
    public string Status { get => field; private set => Set(ref field,value); } = "";
    public ActionCommand Reload { get; }
    public ActionCommand Import { get; }
    public ActionCommand Backup { get; }
    public ActionCommand Restore { get; }
    public ActionCommand Previous { get; }
    public ActionCommand Remove { get; }
    public ActionCommand Bind { get; }
    public ActionCommand Cancel { get; }

    public Choice[] Devices { get; }
    public Choice? Device { get => field; set { if (Set(ref field,value)) Notify(nameof(Binding)); } }
    public string Binding
    {
        get
        {
            if (Device == null || _project == null) return "请选择已保存工程的设备。";
            if (_library == null || _library.Problem != "") return "库不可用，无法核对固定版本。";
            try
            {
                var pin = _library.Binding(_project,Device.Id);
                return pin == null ? "本库未登记绑定" : $"固定版本 · {pin.Key.Maker} / {pin.Key.Product} / {pin.Key.Application} v{pin.Key.Version} · {pin.Fingerprint[..12]}";
            }
            catch (InvalidOperationException e) { return e.Message; }
        }
    }
    public string[] Makers { get; private set; } = [All];
    public string[] Categories { get; private set; } = [All];
    public string[] Versions { get; private set; } = [All];
    public string[] States { get; } = [All,"静态可绑定","仅供查看"];
    public string Query { get => field; set { if (Set(ref field,value)) Filter(); } } = "";
    public string? Maker { get => field; set { if (Set(ref field,value)) Filter(); } } = All;
    public string? Category { get => field; set { if (Set(ref field,value)) Filter(); } } = All;
    public string? Version { get => field; set { if (Set(ref field,value)) Filter(); } } = All;
    public string? State { get => field; set { if (Set(ref field,value)) Filter(); } } = All;
    public ProductEntry[] Results { get; private set; } = [];
    public ProductEntry? Selected
    {
        get => field;
        set
        {
            if (value != null && !Results.Any(e => ReferenceEquals(e,value))) return;
            if (Set(ref field,value)) { Notify(nameof(Details)); Notify(nameof(Fields)); }
        }
    }
    public IEnumerable<StaticField> Fields => Selected == null ? [] : _library!.Fields(Selected);
    public string Details => Selected is not { } e ? "选择左侧产品查看来源、硬件及应用版本。" :
        $"""
        {e.Name}   ·   {e.Status}   {e.Limit}
        厂家 {e.Manufacturer}    分类 {e.Category}
        系列 {Show(e.Series)}    型号 {Show(e.Model)}    订货号 {Show(e.OrderNumber)}
        产品 {e.Key.Product}
        硬件 {e.Key.Hardware} · {e.HardwareName} · 版本 {e.Key.HardwareVersion}
        映射 {e.Key.Assignment}
        应用 {e.ProgramName} · {e.Key.Application} · 原版本 {e.RawVersion}
        来源 {e.Source} · {e.Schema}
        包摘要 {e.Digest}
        定义指纹 {e.Fingerprint}
        """;
    private static string Show(string text) => text == "" ? "未提供" : text;
    private void Filter()
    {
        if (_library == null) return;
        static bool Match(string? filter,string s) => filter is null or All || filter == s;
        Results = _library.Entries.Where(e => Match(Maker,e.Manufacturer) && Match(Category,e.Category) &&
            Match(Version,e.Key.Version.ToString()) && Match(State,e.Status) && e.Matches(Query)).ToArray();
        Selected = null;
        Notify(nameof(Results));
    }

    public ProductViewModel(ProjectEditor editor, string folder, Guid? device = null)
    {
        _editor = editor;
        _project = editor.Current;
        _folder = folder;
        Devices = _project == null ? [] : _project.Data.Nodes.Where(n => n.Kind == Kind.设备)
            .Select(n => new Choice(n.Id,_project.Label(n))).ToArray();
        Device = Devices.FirstOrDefault(c => c.Id == device);
        ActionCommand Run(string action) => new(() => { if (!Busy) Pending = Execute(action); });
        Reload=Run("载入"); Import=Run("导入"); Backup=Run("备份"); Restore=Run("恢复");
        Previous=Run("恢复上版"); Remove=Run("删除"); Bind=Run("绑定"); Cancel=new(() => _job?.Cancel());
    }

    private void Refresh(ProductLibrary db)
    {
        Selected = null;
        _library = db;
        Makers = [All,..db.Entries.Select(e => e.Manufacturer).Distinct().Order()];
        Categories = [All,..db.Entries.Select(e => e.Category).Distinct().Order()];
        Versions = [All,..db.Entries.Select(e => e.Key.Version).Distinct().Order().Select(v=>v.ToString())];
        Maker=Category=Version=State=All;
        Query="";
        Filter();
        Status = db.Problem == "" ? $"本机产品库 · {db.Entries.Length} 个版本 · {db.Pins.Length} 条固定引用" : db.Problem;
        Notify("");
    }

    private async Task Execute(string action)
    {
        using var job = new CancellationTokenSource();
        _job=job;
        Progress=0;
        Status=action+"中…";
        Report="";
        Notify("");
        try
        {
            if (action == "载入") { Refresh(await Task.Run(() => ProductLibrary.Open(_folder))); return; }
            var db = _library ?? throw new InvalidOperationException("请先重新载入。");
            var product = Selected;
            var device = Device;
            var project = _project;
            var token = job.Token;
            var progress = new Progress<int>(n => { if (_job == job) Progress=n; });
            string? path = null;
            Status="已取消，未提交更改。";
            if (action is "导入" or "备份" or "恢复" && (path=Pick(action)) == null) return;
            if (action == "备份")
            {
                await Task.Run(() => db.Backup(path!,token));
                Status="已验证并保存备份。";
                return;
            }
            if (action is "绑定" or "删除" && product == null) throw new InvalidOperationException("请选择产品版本。");
            if (action == "绑定")
            {
                if (device == null || project == null || _editor.Dirty || _editor.FileName == null ||
                    !ReferenceEquals(project,_editor.Current) || !Devices.Contains(device))
                    throw new InvalidOperationException("请选择已保存的当前工程设备。");
                if (project.Data.Configuration(device.Id)!=null && (path=Pick("导入"))==null) return;
                if (project.Data.Links.Any(l=>l.Device == device.Id) && (path=Pick("来源")) == null) return;
            }
            Status="检查资料及差异…";
            var draft = await Task.Run(() => action switch
            {
                "导入" => db.PreviewImport(path!,token,progress),
                "绑定" => db.PreviewBind(project!,device!.Id,product!,path,token),
                "删除" => db.PreviewRemove(product!),
                _ => db.PreviewRestore(path)
            });
            token.ThrowIfCancellationRequested();
            Report=draft.Report;
            if (!draft.Changes) { Status="已存在，无需写入。"; return; }
            if (!Confirm(action+"预览\n"+Report)) { Status="已取消，未提交更改。"; return; }
            Status="校验并写入产品库…";
            Refresh(await Task.Run(() => db.Commit(draft,true,_editor.Current,token)));
            Status=action+"完成。"+Status;
        }
        catch (OperationCanceledException) { Status="已取消。"; }
        catch (Exception e) { Status=action+"失败。"+e.Message; Report=Status; }
        finally { _job=null; Notify(""); }
    }
}
