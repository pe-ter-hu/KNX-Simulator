using Knx.Projects;

namespace Knx.Application;

public sealed class ImportDraft
{
    internal ImportDraft(object owner, CheckedProject? before, ProjectSnapshot snapshot,
        EtsImport source, string description)
        => (Owner, Before, Snapshot, Source, Description) = (owner, before, snapshot, source, description);
    internal object Owner { get; }
    internal CheckedProject? Before { get; }
    internal ProjectSnapshot Snapshot { get; }
    public EtsImport Source { get; }
    public string Description { get; }
}

public sealed partial class ProjectEditor
{
    private object _importContext = new();
    private readonly Dictionary<string, string> _imports = [];

    // 与编辑草稿共用串行工作区约定。读取阶段不调用 LoadAsync，避免发布中间索引。
    public ImportDraft PreviewImport(string file, CancellationToken token = default, IProgress<int>? progress = null)
    {
        Guard(false);
        var context = _importContext;
        var before = Current;
        var snapshot = _session.Current;
        var source = EtsImport.Preview(file, token, progress);
        string notes = before?.Data.Notes ?? "";
        bool same = _imports.ContainsKey(source.Digest) || notes.EndsWith(" " + source.Digest, StringComparison.Ordinal)
            || _session.Source.Project?.Digest == source.Digest;
        bool revision = _imports.ContainsValue(source.Origin) || notes.Contains($" {source.Origin} ", StringComparison.Ordinal);
        string comparison = same ? "相同文件摘要，重复来源" : revision ? "来源标识相同，摘要不同，可能是不同修订" :
            "当前工程及本会话未匹配到相同来源";
        if (before != null)
        {
            var next = new CheckedProject(source.Candidate);
            var addresses = before.Data.Nodes.Where(n => n.Kind is Kind.组地址 or Kind.设备)
                .Select(n => (n.Kind,before.Address(n))).ToHashSet();
            int collisions = next.Data.Nodes.Count(n => n.Kind is Kind.组地址 or Kind.设备 &&
                addresses.Contains((n.Kind,next.Address(n))));
            comparison += $"。当前工程 {before.Data.Id}，同名工程 {(before.Data.Name == next.Data.Name ? "是" : "否")}，同址 {collisions} 项";
        }
        token.ThrowIfCancellationRequested();
        return new(context,before,snapshot,source,$"{comparison}。不合并，不覆盖。\n{source.Report}");
    }

    public void ApplyImport(ImportDraft draft, string destination, bool confirmed, CancellationToken token = default)
    {
        if (!confirmed) return;
        token.ThrowIfCancellationRequested();
        Guard(false);
        if (draft.Owner != _importContext || !ReferenceEquals(draft.Before,Current) || !ReferenceEquals(draft.Snapshot,_session.Current))
            throw new InvalidOperationException("工程或索引已变化，请重新预览。");
        var path = Path.GetFullPath(destination);
        if (!path.EndsWith(".knxwork", StringComparison.OrdinalIgnoreCase) || File.Exists(path) ||
            Directory.Exists(path) || File.Exists(path + ".bak") || Directory.Exists(path + ".bak"))
            throw new IOException("请选择未被占用的新 .knxwork 路径及备份位置。");
        var source = draft.Source;
        source.CheckSource();
        var next = new CheckedProject(Rebind(source.Candidate));
        var index = BuildIndex(next);
        string report = path + ".import.txt";
        string temp = report + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string stamp;
        token.ThrowIfCancellationRequested();
        // 先完成记录，最后以新工程出现为提交点。中断残留的报告不能作为工程打开。
        var temporary = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var stream = temporary)
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(draft.Description));
                stream.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,report);
            try { stamp = ProjectStore.Save(path,next.Data,null); }
            catch
            {
                if (File.Exists(report) && File.ReadAllText(report) == draft.Description) File.Delete(report);
                throw;
            }
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 临时报告永不加载。 */ }
        }

        _session.SwitchEditor(index);
        Current = next;
        FileName = path;
        _stamp = stamp;
        Dirty = false;
        _history.Clear();
        ResetOrigins(next.Data,imported:true);
        SaveOrigins(next.Data);
        _importContext = new();
        _imports[source.Digest] = source.Origin;
    }
}
