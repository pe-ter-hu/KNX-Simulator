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
    public string OriginWarning { get; private set; } = "";
    private const string Incomplete = "设备标识历史无法核实。请恢复同版来源凭据后重开，或另存独立副本。暂不能指定设备标识或确认无关联绑定。";

    private static HashSet<Guid> DeviceIds(Engineering data) =>
        data.Nodes.Where(n => n.Kind == Kind.设备).Select(n => n.Id).ToHashSet();

    private void ResetOrigins(Engineering? source, bool recover = false, bool imported = false)
    {
        _saved = recover ? null : source;
        _manual = [];
        _used = source == null ? [] : DeviceIds(source);
        _knownHistory = true;
        OriginWarning = "";
        if (source == null || imported) return;
        var (active,earlier) = ManualDeviceEvidence.Inspect(source,recover);
        _manual = active.Where(_used.Contains).ToImmutableHashSet();
        _knownHistory = earlier != null;
        if (earlier != null) _used.UnionWith(earlier);
        else OriginWarning = Incomplete;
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
        // 历史缺失不能靠重复保存补全。另存的新工程有独立标识空间，不继承旧库引用。
        bool copy = previous != null && previous.Id != data.Id;
        if (!_knownHistory && !copy) { OriginWarning = Incomplete; return; }
        try
        {
            string path = ManualDeviceEvidence.FileName(data.Id);
            var present = DeviceIds(data);
            var ids = _manual.Where(present.Contains).Order().ToArray();
            var retired = copy ? Array.Empty<Guid>() : _used.Except(present).Order().ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 先写清单，再发布主凭据。已有清单即使撤销后为空也须写入本版空集合。
            bool tracked = retired.Length > 0 || File.Exists(path+".retired");
            if (tracked)
                WriteOrigins(path+".retired",ManualDeviceEvidence.Encode(data,retired,retired:true));
            // 与 M8 备份对齐，重复保存及仅修订号变化时保留有效上版。
            bool rotate = previous != null && previous.Id == data.Id &&
                (previous.Name != data.Name || previous.Notes != data.Notes ||
                 !previous.Nodes.SequenceEqual(data.Nodes) || !previous.Links.SequenceEqual(data.Links));
            WriteOrigins(path,ManualDeviceEvidence.Encode(data,ids,tracked:tracked),rotate);
            _saved = data;
            OriginWarning = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            OriginWarning = "工程已保存，设备标识凭据未同步。请解除目录占用或恢复写权限，在本会话再次保存。重开后须核对来源。";
        }
    }
}
