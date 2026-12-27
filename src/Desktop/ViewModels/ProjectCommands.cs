using Knx.Application;

namespace Knx.ViewModels;

public sealed partial class ShellViewModel
{
    public EngineeringViewModel Manager { get; private set; } = null!;
    private long _projectRequest;
    public Task ProjectTask { get; private set; } = Task.CompletedTask;
    public ActionCommand OpenProject { get; private set; } = null!;
    public ActionCommand CancelProject { get; private set; } = null!;
    public ActionCommand ClearProject { get; private set; } = null!;
    public string ProjectStatus { get => field; private set => Set(ref field, value); } = "只读导入 · 不会发送报文";
    public int ProjectProgress { get => field; private set => Set(ref field, value); }
    public bool Loading { get => field; private set => Set(ref field, value); }
    public string ProjectDetails { get => field; private set => Set(ref field, value); } = "";
    private ProjectSession Projects => _workspace.Projects;

    private void SetupProject(Func<string?>? choose)
    {
        Manager = new(Projects.Editor, () =>
        {
            OpenProject.Refresh();
            ClearProject.Refresh();
            Notify(nameof(IndexState));
            if (!Manager.Busy && !Loading)
                FinishProject(Manager.CanImport ? "可编辑工程已关闭，恢复原只读上下文。" : Manager.Header + " · 仅更新后续记录");
        });
        OpenProject = new(() =>
        {
            if (choose?.Invoke() is string path) ProjectTask = ImportAsync(path);
        }, () => !_closed && choose != null && Manager.CanImport);
        CancelProject = new(() =>
        {
            ++_projectRequest;
            Projects.Cancel();
            FinishProject("已取消，保留当前索引。");
        }, () => Loading);
        ClearProject = new(() =>
        {
            ++_projectRequest;
            Projects.Clear();
            FinishProject("已卸载工程与产品，已有记录保留原解释。");
        }, () => Manager.CanImport && (Loading || Projects.Current.Project != null || Projects.Current.Catalog != null));
    }

    private void FinishProject(string status)
    {
        Loading = false;
        ProjectStatus = status;
        var snapshot = Projects.Current;
        var project = snapshot.Project;
        var catalog = snapshot.Catalog;
        var lines = new List<string>();
        foreach (var file in new[] { project, catalog })
        {
            if (file == null) continue;
            lines.Add($"{file.Source} · {file.Creator} {file.ToolVersion} · {file.Schema}");
            lines.Add($"产品 {file.Products.Count} · 应用 {file.Programs.Count} · 对象定义 {file.Programs.Values.Sum(a => a.Definitions.Count)}");
            lines.AddRange(file.Products.Values.Take(5).Select(p => $"{p.Manufacturer} · {p.Name} {p.Model} · 硬件版本 {p.Version}"));
            lines.AddRange(file.Programs.Values.Take(5).Select(a => $"{a.Name} · 应用版本 {a.Version}"));
        }
        lines.AddRange(snapshot.Warnings.Take(10));
        ProjectDetails = string.Join("\n", lines);
        Notify(nameof(IndexState));
        CancelProject.Refresh();
        ClearProject.Refresh();
    }

    private async Task ImportAsync(string path)
    {
        long request = ++_projectRequest;
        ProjectProgress = 0;
        Loading = true;
        ProjectStatus = "正在只读加载…";
        CancelProject.Refresh();
        ClearProject.Refresh();
        var progress = new System.Progress<int>(value => { if (Loading && request == _projectRequest) ProjectProgress = value; });
        try
        {
            bool loaded = await Projects.LoadAsync(path, _fileStop.Token, progress);
            if (_closed || request != _projectRequest) return;
            var s = Projects.Current;
            string status = s.Project is { } p ? $"{p.Devices.Length} 台设备 · {p.Groups.Length} 个组地址 · {s.Objects.Length} 个对象" : "无工程";
            if (s.Catalog is { } c) status += $" · {c.Products.Count} 个独立产品";
            if (s.Warnings.Length > 0) status += $" · 部分支持，{s.Warnings.Length} 项提示，悬停查看";
            FinishProject(loaded ? status : "已取消。");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Xml.XmlException or NotSupportedException or ArgumentException or OperationCanceledException or OverflowException)
        {
            if (!_closed && request == _projectRequest)
                FinishProject("导入失败，保留原索引。" + (e is System.Xml.XmlException ? "XML 结构异常或含禁止的声明。" : e.Message));
        }
    }
}
