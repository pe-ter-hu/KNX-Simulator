using System.Text.Json;

namespace Knx.Projects;

// 仅提供本机凭据的校验与编码。确认编辑、历史回退及成功保存后的写入由 ProjectEditor 负责。
public static class ManualDeviceEvidence
{
    private sealed record Receipt(Guid Project, Guid[] Devices, string Digest);
    private const string Retired = "已使用";

    public static string FileName(Guid project)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length == 0) throw new IOException("本机来源目录不可用。");
        return Path.Combine(local,"KNX-Simulator","Products","Origins",project.ToString("N")+".json");
    }

    // 沿用本机凭据结构。摘要限定具体工程快照，旧版仅凭两项 GUID 无法排除撤销污染。
    private static string Digest(Guid project, Guid[] devices, string scope)
        => ProductPackage.Hash(new { Project=project, Devices=devices, Scope=scope });

    public static byte[] Encode(Engineering data, Guid[] devices, bool retired = false)
    {
        var scope = retired ? Retired : ProductPackage.Hash(data);
        return JsonSerializer.SerializeToUtf8Bytes(new Receipt(data.Id,devices,Digest(data.Id,devices,scope)));
    }

    private static Guid[]? Read(Guid project, string suffix, string scope)
    {
        try
        {
            using var stream = File.OpenRead(FileName(project)+suffix);
            if (stream.Length is <= 0 or > 5_000_000) return null;
            var r = JsonSerializer.Deserialize<Receipt>(stream);
            if (r?.Project == project && r.Devices is {Length:<=100000} &&
                r.Digest == Digest(project,r.Devices,scope)) return r.Devices;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    public static Guid[] Active(Engineering source, bool recover = false)
    {
        var scope = ProductPackage.Hash(source);
        var ids = Read(source.Id,"",scope);
        if (recover && ids is not {Length:>0}) ids = Read(source.Id,".bak",scope);
        return ids ?? [];
    }

    public static Guid[]? UsedEarlier(Guid project) => Read(project,".retired",Retired);

    internal static bool Has(Engineering project, Guid device) => Active(project).Contains(device);
}
