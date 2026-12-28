using System.Collections.Immutable;
using Knx.Projects;

namespace Knx.Application;

public sealed partial class ProjectEditor
{
    // 有效资格随工程历史回退。用过的标识不能随撤销或历史淘汰而释放。
    private ImmutableHashSet<Guid> _manual = [];
    private HashSet<Guid> _used = [];
    private Engineering? _saved;
    private bool _knownHistory;

    private static HashSet<Guid> DeviceIds(Engineering data) =>
        data.Nodes.Where(n => n.Kind == Kind.设备).Select(n => n.Id).ToHashSet();

    private void ResetOrigins(Engineering? source, bool recover = false, bool imported = false)
    {
        _saved = recover ? null : source;
        _manual = [];
        _used = source == null ? [] : DeviceIds(source);
        _knownHistory = true;
        if (source == null || imported) return;
        _manual = ManualDeviceEvidence.Active(source,recover).Where(_used.Contains).ToImmutableHashSet();
        if (recover) return;
        var earlier = ManualDeviceEvidence.UsedEarlier(source.Id);
        _knownHistory = earlier != null;
        if (earlier != null) _used.UnionWith(earlier);
    }

    private static void WriteOrigins(string path, byte[] bytes, bool rotate = false)
    {
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllBytes(temp,bytes);
            if (rotate && File.Exists(path)) File.Replace(temp,path,path+".bak");
            else File.Move(temp,path,true);
        }
        finally { File.Delete(temp); }
    }

    // 仅在工程已成功保存后调用。空集合也要同步。凭据故障不回滚工程，
    // 旧凭据与新快照不匹配时拒绝绑定，再次保存可重试。
    private void SaveOrigins(Engineering data)
    {
        var previous = _saved;
        _saved = data;
        try
        {
            string path = ManualDeviceEvidence.FileName(data.Id);
            var present = DeviceIds(data);
            var ids = _manual.Where(present.Contains).Order().ToArray();
            var retired = _used.Except(present).Order().ToArray();
            if (ids.Length == 0 && retired.Length == 0 && !File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 退役清单只用于拒绝复用。不能用损坏的清单签发新增资格或覆盖原清单。
            if (_knownHistory && retired.Length > 0)
                WriteOrigins(path+".retired",ManualDeviceEvidence.Encode(data,retired,retired:true));
            // 与 M8 备份对齐，重复保存及仅修订号变化时保留有效上版。
            bool rotate = previous != null && previous.Id == data.Id &&
                (previous.Name != data.Name || previous.Notes != data.Notes ||
                 !previous.Nodes.SequenceEqual(data.Nodes) || !previous.Links.SequenceEqual(data.Links));
            WriteOrigins(path,ManualDeviceEvidence.Encode(data,ids),rotate);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
