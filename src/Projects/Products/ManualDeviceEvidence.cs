using System.Text.Json;

namespace Knx.Projects;

// 仅校验和编码本机凭据。主凭据明确区分从未退役和必须核对清单两种状态。
// 两个文件都限定到工程快照（包括修订号），不能把其他修订的有效清单当作本版清单。
public static class ManualDeviceEvidence
{
    private sealed record Receipt(Guid Project, Guid[] Devices, string Digest);
    private const string Initial = "/初始", Tracked = "/有清单", Retired = "/退役";

    public static string FileName(Guid project)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length == 0) throw new IOException("本机来源目录不可用。");
        return Path.Combine(local,"KNX-Simulator","Products","Origins",project.ToString("N")+".json");
    }

    private static string Digest(Guid project, Guid[] devices, string scope)
        => ProductPackage.Hash(new { Project=project, Devices=devices, Scope=scope });

    public static byte[] Encode(Engineering data, Guid[] devices, bool retired = false, bool tracked = false)
    {
        if (devices.Length > 100000) throw new IOException("设备标识记录超限。");
        string scope = ProductPackage.Hash(data)+(retired ? Retired : tracked ? Tracked : Initial);
        return JsonSerializer.SerializeToUtf8Bytes(new Receipt(data.Id,devices,Digest(data.Id,devices,scope)));
    }

    private static Receipt? Read(Guid project, string suffix)
    {
        try
        {
            using var stream = File.OpenRead(FileName(project)+suffix);
            if (stream.Length is <= 0 or > 5_000_000) return null;
            var r = JsonSerializer.Deserialize<Receipt>(stream);
            return r?.Project == project && r.Devices is {Length:<=100000} ? r : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // 恢复将分配新工程 ID，只提取与上版快照一致的手建来源，不传递历史或固定引用。
    public static (Guid[] Active, Guid[]? Earlier) Inspect(Engineering data, bool recover = false)
    {
        var scope = ProductPackage.Hash(data);
        bool Matches(Receipt? r,string role) =>
            r != null && r.Digest == Digest(data.Id,r.Devices,scope+role);
        var main = Read(data.Id,"");
        if (recover)
        {
            if (!Matches(main,Initial) && !Matches(main,Tracked)) main = Read(data.Id,".bak");
            return (Matches(main,Initial) || Matches(main,Tracked) ? main!.Devices : [],[]);
        }
        if (Matches(main,Initial)) return (main!.Devices,[]);
        if (!Matches(main,Tracked)) return ([],null);
        var list = Read(data.Id,".retired");
        return Matches(list,Retired) ? (main!.Devices,list!.Devices) : (main!.Devices,null);
    }

    internal static bool ValidPrevious(Engineering data)
    {
        var r = Read(data.Id,".bak");
        string scope = ProductPackage.Hash(data);
        return r != null && (r.Digest == Digest(data.Id,r.Devices,scope+Initial) ||
            r.Digest == Digest(data.Id,r.Devices,scope+Tracked));
    }

    internal static bool Has(Engineering project, Guid device)
    {
        var (active,earlier) = Inspect(project);
        return earlier != null && active.Contains(device) && !earlier.Contains(device);
    }
}
