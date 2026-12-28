using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Knx.Projects;

public sealed record StoredProject(Engineering Data, string Stamp, bool Migrated);

public static partial class ProjectStore
{
    private const int Maximum = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, MaxDepth = 16,
        Converters = { new KindConverter() }
    };
    // 默认枚举转换器会合并逗号分隔的名称。两个版本只允许单一正式名称。
    private sealed class KindConverter : JsonConverter<Kind>
    {
        private static readonly Dictionary<string, Kind> Names =
            Enum.GetValues<Kind>().ToDictionary(k => k.ToString(), StringComparer.Ordinal);

        public override Kind Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && Names.TryGetValue(reader.GetString()!, out var kind)
                ? kind : throw new JsonException("非法工程对象类型。");

        public override void Write(Utf8JsonWriter writer, Kind value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException("未知工程对象类型。"));
    }

    private sealed record Envelope(int Version, string Digest, JsonElement Project);
    private sealed record Legacy(Guid Id, long Revision, string Name, ImmutableArray<Node> Nodes,
        ImmutableArray<SourceLink> Links);

    private static string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value));

    private static byte[] Bytes(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > Maximum) throw new InvalidDataException("工程为空或超过 32 MiB。");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static StoredProject Decode(byte[] bytes)
    {
        try
        {
            var file = JsonSerializer.Deserialize<Envelope>(bytes, Strict);
            if (file == null || file.Version is not (1 or 2 or 3))
                throw new InvalidDataException("不支持的工程格式版本。");
            if (file.Digest != Hash(System.Text.Encoding.UTF8.GetBytes(file.Project.GetRawText())))
                throw new InvalidDataException("工程内容校验失败。");
            Engineering? data;
            if (file.Version == 1)
            {
                var old = file.Project.Deserialize<Legacy>(Strict) ?? throw new InvalidDataException("旧工程为空。");
                data = new(old.Id, old.Revision, old.Name, "", old.Nodes, old.Links);
            }
            else
            {
                if (file.Project.ValueKind!=JsonValueKind.Object ||
                    file.Project.TryGetProperty("Configurations",out var configurations)!=(file.Version==3) ||
                    file.Version==3 && configurations.ValueKind!=JsonValueKind.Object ||
                    file.Project.TryGetProperty("Devices",out _))
                    throw new InvalidDataException("工程格式与实例配置不一致。");
                data = file.Project.Deserialize<Engineering>(Strict);
            }
            if (data == null) throw new InvalidDataException("工程数据为空。");
            _ = new CheckedProject(data);
            return new(data, Hash(bytes), file.Version == 1);
        }
        catch (JsonException e) { throw new InvalidDataException("工程结构损坏或必需字段错误。", e); }
    }

    public static StoredProject Read(string path)
    {
        var bytes = Bytes(path);
        var result = Decode(bytes);
        if (result.Migrated) Backup(path + ".v1.bak", bytes);
        return result;
    }

    private static void Backup(string path, byte[] bytes)
    {
        if (File.Exists(path))
        {
            if (!Bytes(path).AsSpan().SequenceEqual(bytes))
                throw new IOException("已有不同的迁移备份，请先保留并移走。");
            return;
        }
        WriteTemp(path, bytes, tmp => File.Move(tmp, path));
    }

    private static void WriteTemp(string path, byte[] bytes, Action<string> commit)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes);
                f.Flush(true);
            }
            var check = Bytes(tmp);
            if (!check.AsSpan().SequenceEqual(bytes)) throw new IOException("临时文件回读不一致。");
            Decode(check);
            commit(tmp);
        }
        finally
        {
            try { File.Delete(tmp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 孤立临时文件不作恢复依据。 */ }
        }
    }

    // null 仅允许新文件。写入同一路径时用互斥文件及打开时的摘要防止覆盖并发改动。
    public static string Save(string path, Engineering data, string? expected, bool confirmUpgrade = false)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path))?.EndsWith(".v2-archive",StringComparison.OrdinalIgnoreCase)==true)
            throw new InvalidOperationException("升级存档只读，请使用独立副本。");
        if (!path.EndsWith(".knxwork", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请使用 .knxwork 工程文件。");
        _ = new CheckedProject(data);
        var payload = JsonSerializer.SerializeToElement(data, Strict);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(data.Configurations==null ? 2 : 3,
            Hash(System.Text.Encoding.UTF8.GetBytes(payload.GetRawText())), payload), Strict);
        if (bytes.Length > Maximum) throw new InvalidDataException("工程超过 32 MiB。");
        string stamp = Hash(bytes);
        using var guard = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        WriteTemp(path, bytes, tmp =>
        {
            if (expected == null) File.Move(tmp, path);
            else
            {
                var prior = Decode(Bytes(path));
                if (prior.Stamp != expected || prior.Data.Id != data.Id)
                    throw new IOException("原工程已被修改，请另存为或重新打开。");
                string backup = path + ".bak";
                if (Directory.Exists(backup)) throw new IOException("上版备份路径已被目录占用。");
                if (File.Exists(backup))
                {
                    var previous = Decode(Bytes(backup));
                    if (previous.Data.Id != prior.Data.Id || previous.Data.Revision > prior.Data.Revision ||
                        previous.Data.Revision == prior.Data.Revision && previous.Stamp != prior.Stamp && !previous.Migrated)
                        throw new IOException("已有备份不属于当前工程历史，请先保留备份并另存。");
                }
                if (prior.Data.Configurations!=null && data.Configurations==null)
                    throw new InvalidDataException("禁止自动降级 v3。");
                if (prior.Data.Configurations==null && data.Configurations!=null)
                {
                    if (!confirmUpgrade || prior.Migrated) throw new InvalidOperationException("请先确认 v2 升级预览。");
                    ArchiveV2(path,prior);
                }
                if (prior.Migrated)
                {
                    if (Hash(Bytes(path + ".v1.bak")) != prior.Stamp)
                        throw new IOException("迁移备份已被修改，请核对原件。");
                }
                else if (prior.Data.SameContent(data))
                {
                    // 校验全部通过后，重复保存保留原件。撤销后仅修订号变化也不轮换备份。
                    if (prior.Data.Revision == data.Revision) stamp = prior.Stamp;
                    else File.Replace(tmp, path, null);
                    return;
                }
                File.Replace(tmp, path, backup);
            }
        });
        return stamp;
    }
}
