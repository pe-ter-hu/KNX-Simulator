using System.Text.Json;

namespace Knx.Projects;

// M8 v2 无来源字段。仅为本机通过新增操作创建并已保存的设备留正向凭据。
// 证据与产品库各自独立，不从备注、型号、导入报告或“没有关联”反推手建。
public sealed class ManualDeviceEvidence
{
    private sealed record Receipt(Guid Project, Guid[] Devices, string Digest);
    private readonly HashSet<Guid> _manual = [];
    private bool _changed;

    private static string FileName(Guid project)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length == 0) throw new IOException("本机来源目录不可用。");
        return Path.Combine(local,"KNX-Simulator","Products","Origins",project.ToString("N")+".json");
    }

    private static Guid[] Read(Guid project)
    {
        try
        {
            string path = FileName(project);
            if (!File.Exists(path)) return [];
            using var stream = File.OpenRead(path);
            if (stream.Length is <= 0 or > 5_000_000) return [];
            var r = JsonSerializer.Deserialize<Receipt>(stream);
            if (r?.Project == project && r.Devices is {Length:<=100000} &&
                r.Digest == ProductPackage.Hash(new {r.Project,r.Devices})) return r.Devices;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    internal static bool Has(Guid project, Guid device) => Read(project).Contains(device);

    public void Reset(Engineering? source = null, bool copy = false)
    {
        _manual.Clear();
        if (source != null) _manual.UnionWith(Read(source.Id));
        _changed = copy;
    }

    public void Added(CheckedProject before, CheckedProject after, Guid device)
    {
        if (before.Data.Id == after.Data.Id && after.Get(device).Kind == Kind.设备 &&
            !before.Data.Nodes.Any(n => n.Id == device) && _manual.Add(device)) _changed = true;
    }

    // 仅在工程已成功提交后保存。无法写入凭据时仍可使用工程，产品绑定按证据不足处理。
    public void Saved(Engineering data, bool copy)
    {
        if ((!copy && !_changed) || _manual.Count == 0) return;
        var devices = data.Nodes.Where(n => n.Kind == Kind.设备 && _manual.Contains(n.Id))
            .Select(n => n.Id).Order().ToArray();
        if (devices.Length == 0) return;
        try
        {
            string path = FileName(data.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
            var receipt = new Receipt(data.Id,devices,ProductPackage.Hash(new {Project=data.Id,Devices=devices}));
            try
            {
                File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(receipt));
                File.Move(temp,path,true);
                _changed = false;
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _changed = true; }
    }
}
