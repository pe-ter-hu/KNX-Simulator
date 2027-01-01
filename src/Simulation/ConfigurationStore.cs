using System.Text.Json;
using System.Text.Json.Serialization;
using Knx.Events;

namespace Knx.Simulation;

// 只在独立目录操作固定文件。半写临时文件不作为恢复候选，不遍历或清扫其他文件。
public sealed class ConfigurationStore
{
    private const int Limit = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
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

    public Configuration Open(ProjectView? view, bool backup = false)
    {
        VerifyPath();
        return Read(backup ? Backup : Main, view);
    }

    public void Save(Configuration config, ProjectView? view)
    {
        config.Validate(view);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(config, Options);
        if (bytes.Length > Limit) throw new InvalidDataException("配置超过 4 MiB。");
        VerifyPath();
        Directory.CreateDirectory(_folder);
        using var gate = new FileStream(Main + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string temp = Main + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            Read(temp, view);
            VerifyPath();
            if (!File.Exists(Main)) File.Move(temp, Main);
            else
            {
                // 已损坏或非当前版本的原件另存，以免覆盖上一次可用备份。
                string previous = Backup;
                try { Read(Main, view); }
                catch (Exception ex) when (ex is InvalidDataException or JsonException)
                { previous = Main + "." + Guid.NewGuid().ToString("N") + ".old"; }
                File.Replace(temp, Main, previous);
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
