using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Knx.Events;

namespace Knx.Simulation;

// 只在独立目录操作固定文件。半写临时文件不作为恢复候选，不遍历或清扫其他文件。
public sealed class ConfigurationStore
{
    // 主文件和备份共同构成一次读取的版本。默认版本只允许首次创建。
    public readonly record struct Revision(string? Primary, string? Backup)
    {
        public bool Exists => Primary != null || Backup != null;
    }

    private sealed class ExactEnum<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly Dictionary<string,T> Names = Enum.GetValues<T>()
            .ToDictionary(x => x.ToString(), StringComparer.Ordinal);
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && Names.TryGetValue(reader.GetString()!, out var item))
                return item;
            throw new JsonException($"{typeof(T).Name} 必须是格式 1 定义的单个枚举名称。");
        }
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException("未知枚举值。"));
    }

    private const int Limit = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 16,
        Converters = { new ExactEnum<DeviceKind>(), new ExactEnum<Channel>(),
            new ExactEnum<Direction>(), new ExactEnum<Failure>() }
    };

    private readonly string _folder;
    private string Main => Path.Combine(_folder, "devices.knxsim");
    private string Backup => Main + ".bak";

    public ConfigurationStore(string root)
    {
        _folder = Path.GetFullPath(Path.Combine(root, "VirtualDevices"));
        for (var dir = new DirectoryInfo(_folder); dir != null; dir = dir.Parent)
            if (dir.Name.TrimEnd('.', ' ').Equals("Programming-Sim", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("拒绝使用编程演练目录。");
    }

    private void VerifyPath()
    {
        for (var dir = new DirectoryInfo(_folder); dir != null; dir = dir.Parent)
            if (dir.LinkTarget != null || dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("模拟目录不可通过链接访问。");
        foreach (string file in new[] { Main, Backup, Main + ".lock" })
            if (new FileInfo(file).LinkTarget != null || File.Exists(file) && File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("拒绝模拟文件链接。");
    }

    private static Configuration Read(string file, ProjectView? view)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > Limit) throw new InvalidDataException("配置为空或超过 4 MiB。");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("读取期间配置变化。");
        var candidate = JsonSerializer.Deserialize<Configuration>(bytes, Options) ?? throw new InvalidDataException("配置为空。");
        candidate.Validate(view);
        return candidate;
    }

    private static string? Stamp(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            // 超长原件不能作为配置，但仍允许打开同目录的可用备份。替换时保全整个原件。
            string digest = stream.Length > Limit ? "oversize" : Convert.ToHexString(SHA256.HashData(stream));
            return $"{File.GetLastWriteTimeUtc(file).Ticks}:{stream.Length}:{digest}";
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public Revision Inspect()
    {
        VerifyPath();
        return new(Stamp(Main), Stamp(Backup));
    }

    private void Require(Revision expected)
    {
        if (Inspect() != expected)
            throw new InvalidDataException("磁盘主配置或备份已变化。未写入，请重新打开并核对。");
    }

    public (Configuration Config, Revision Version) Load(ProjectView? view, bool backup = false)
    {
        var before = Inspect();
        var config = Read(backup ? Backup : Main,view);
        Require(before);
        return (config, before);
    }

    // 原单文档调用保留最近一次成功读取或写入的版本。桌面每个窗口独立持有显式版本。
    private readonly Lock _document = new();
    private Revision _observed;
    private bool _recovered;
    public Configuration Open(ProjectView? view, bool backup = false)
    {
        lock (_document)
        {
            var loaded = Load(view, backup);
            _observed = loaded.Version;
            _recovered = backup;
            return loaded.Config;
        }
    }

    public void Save(Configuration config, ProjectView? view)
    {
        lock (_document)
        {
            _observed = Save(config, view, _observed, _recovered);
            _recovered = false;
        }
    }

    private static bool Valid(string path, ProjectView? view)
    {
        try { Read(path,view); return true; }
        catch (Exception ex) when (ex is InvalidDataException or JsonException) { return false; }
    }

    public Revision Save(Configuration config, ProjectView? view, Revision expected,
        bool preserveBackup = false)
    {
        config.Validate(view);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(config, Options);
        if (bytes.Length > Limit) throw new InvalidDataException("配置超过 4 MiB。");
        VerifyPath();
        Directory.CreateDirectory(_folder);
        using var gate = new FileStream(Main + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Require(expected);
        if (expected.Primary != null && new FileInfo(Main).Length == bytes.Length &&
            File.ReadAllBytes(Main).AsSpan().SequenceEqual(bytes)) return expected;

        string temp = Main + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            Read(temp,view);
            // 恢复或确认替换未读的配置时，保留备份。无法校验的原件同样单独留存。
            bool rotate = expected.Primary != null && !preserveBackup && Valid(Main,view) &&
                (expected.Backup == null || Valid(Backup,view));
            string previous = rotate ? Backup : Main + "." + Guid.NewGuid().ToString("N") + ".old";
            Require(expected);
            if (expected.Primary == null) File.Move(temp, Main);
            else File.Replace(temp, Main, previous);
            return Inspect();
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
