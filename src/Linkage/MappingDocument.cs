using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;

namespace Knx.Linkage;

// 文档不含授权、会话、状态或队列。允许打开结构完整但引用已失效的文件以便人工解除。
public sealed class MappingDocument
{
    private sealed record FileData(int Format,Route[] Routes);
    private const int Limit = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false, MaxDepth = 12
    };

    private readonly string _folder;
    private string Main => Path.Combine(_folder,"routes.knxmap");
    private string Backup => Main + ".bak";
    private (string? Main,string? Backup) _version;
    private bool _recover;
    public bool Loaded { get; private set; }
    public bool IsCurrent() => Loaded && Inspect() == _version;
    public MappingDocument(string root)
    {
        _folder = Path.GetFullPath(Path.Combine(root,"Linkage"));
        Verify();
    }

    private void Verify()
    {
        for (var d = new DirectoryInfo(_folder); d != null; d = d.Parent)
            if (d.LinkTarget != null || d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                d.Name.TrimEnd(' ','.').Equals("Programming-Sim",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("映射目录不可重定向或使用编程目录");
        foreach (var path in new[] { Main, Backup, Main+".lock" })
            if (new FileInfo(path).LinkTarget != null || File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("映射文件不可重定向");
    }

    private static string? Stamp(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            string hash = input.Length <= Limit ? Convert.ToHexString(SHA256.HashData(input)) : "超长";
            return $"{File.GetLastWriteTimeUtc(path).Ticks}-{input.Length}-{hash}";
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private (string? Main,string? Backup) Inspect()
    {
        Verify();
        return (Stamp(Main),Stamp(Backup));
    }

    private static void Validate(Route[] rows)
    {
        if (rows.Length > 512 || rows.Any(x => x == null || x.Project == null || x.Project.Id == Guid.Empty ||
                x.Project.Revision < 0 || x.From == null || x.To == null || x.Id == Guid.Empty ||
                !Enum.IsDefined(x.Flow) || x.DelayMs is < 0 or > 30000) ||
            rows.DistinctBy(x => x.Id).Count() != rows.Length ||
            rows.DistinctBy(x => (x.From,x.To,x.Flow)).Count() != rows.Length)
            throw new InvalidDataException("映射字段或数量非法、编号或方向重复");
    }

    private static Route[] Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > Limit) throw new InvalidDataException("映射文件为空或超过 2 MiB");
        if (JsonSerializer.Deserialize<FileData>(input,Options) is not { Format: 1, Routes: { } rows })
            throw new InvalidDataException("映射格式不支持");
        Validate(rows);
        return rows;
    }

    public Route[] Open(bool backup = false)
    {
        var version = Inspect();
        Route[] rows = !backup && version == default ? [] : Read(backup ? Backup : Main);
        if (Inspect() != version) throw new InvalidDataException("读取期间映射已变化");
        (_version,_recover,Loaded) = (version,backup,true);
        return rows;
    }

    public void Save(Catalog catalog, Route[] routes, bool confirmEmpty = false)
    {
        if (!Loaded || routes.Length == 0 && !confirmEmpty) throw new InvalidOperationException("请先加载，清空需确认");
        var snapshot = routes.ToArray();
        Validate(snapshot);
        foreach (var r in snapshot)
            if (catalog.Problem(r) is { Length: > 0 } issue) throw new InvalidDataException(issue);
        var data = JsonSerializer.SerializeToUtf8Bytes(new FileData(1,snapshot),Options);
        if (data.Length > Limit) throw new InvalidDataException("映射超限");
        Verify();
        Directory.CreateDirectory(_folder);
        using var lease = new FileStream(Main+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        void Require()
        {
            if (Inspect() != _version) throw new InvalidDataException("映射主备已变化，请重新打开");
        }
        Require();
        if (_version.Main != null && new FileInfo(Main).Length == data.Length &&
            File.ReadAllBytes(Main).AsSpan().SequenceEqual(data)) return;
        string temp = Main+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(data);
                stream.Flush(true);
            }
            if (!Read(temp).SequenceEqual(snapshot)) throw new InvalidDataException("暂存核验失败");
            Require();
            if (_version.Main == null) File.Move(temp,Main);
            else File.Replace(temp,Main,_recover ? temp+".old" : Backup);
            _version = Inspect();
            _recover = false;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
