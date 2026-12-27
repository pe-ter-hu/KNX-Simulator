using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace Knx.Projects;

// 只在内存中打开可识别的数据文件。即使附件不参与建模，也检查实际长度及 CRC。
internal static class ArchiveReader
{
    private const int MiB = 1024 * 1024;
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint n = (uint)i;
        for (int b = 0; b < 8; b++) n = (n >> 1) ^ ((n & 1) == 0 ? 0 : 0xedb88320u);
        return n;
    }).ToArray();

    internal static string Read(string path, Action<string, XElement> accept, CancellationToken token,
        IProgress<int>? progress)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is < 22 or > 32 * MiB) throw new InvalidDataException("文件为空、截断或超过 32 MiB。");
        token.ThrowIfCancellationRequested();
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.Entries.Count is 0 or > 1024) throw new InvalidDataException("压缩包为空或超过 1024 项。");
        long total = 0;
        int budget = 800_000, done = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name = e.FullName;
            if (name.Length > 512 || name.Contains('\\') || name.Contains(':') || name.Any(char.IsControl) ||
                name.TrimEnd('/').Split('/').Any(x => x is ".." or "." or "") || !names.Add(name))
                throw new InvalidDataException("路径越界、路径异常或重复条目。");
            if (e.IsEncrypted || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("不支持加密、密码保护或嵌套压缩包。");
            if (e.Length is < 0 or > 16 * MiB || (total += e.Length) > 48 * MiB ||
                e.Length > Math.Max(65536L, e.CompressedLength * 250))
                throw new InvalidDataException("展开大小或压缩比超限。");
        }
        foreach (var e in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            using var stream = e.Open();
            var bytes = new byte[(int)e.Length];
            uint crc = uint.MaxValue;
            for (int pos = 0; pos < bytes.Length;)
            {
                token.ThrowIfCancellationRequested();
                int n = stream.Read(bytes, pos, Math.Min(32768, bytes.Length - pos));
                if (n == 0) throw new InvalidDataException("压缩数据截断。");
                foreach (byte b in bytes.AsSpan(pos, n)) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
                pos += n;
            }
            if (stream.ReadByte() != -1 || ~crc != e.Crc32) throw new InvalidDataException("条目长度或 CRC 校验失败。");
            string name = e.FullName;
            if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                (name.StartsWith("P-", StringComparison.Ordinal) || name.StartsWith("M-", StringComparison.Ordinal)) &&
                name.Count(c => c == '/') == 1)
            {
                if (bytes.AsSpan().StartsWith("PK"u8)) throw new InvalidDataException("不支持受保护的工程数据。");
                var settings = new XmlReaderSettings
                {
                    XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 16 * MiB,
                    IgnoreComments = true, IgnoreProcessingInstructions = true
                };
                // 在建树前限制节点、属性和深度。两遍读取同一份已校验字节。
                using (var r = XmlReader.Create(new MemoryStream(bytes), settings))
                    while (r.Read())
                    {
                        token.ThrowIfCancellationRequested();
                        if (r.Depth > 64 || r.AttributeCount > 128 || (budget -= 1 + r.AttributeCount) < 0)
                            throw new InvalidDataException("XML 深度或节点数超限。");
                    }
                using var reader = XmlReader.Create(new MemoryStream(bytes), settings);
                accept(name, XElement.Load(reader));
            }
            progress?.Report(++done * 85 / archive.Entries.Count);
        }
        file.Position = 0;
        return Convert.ToHexString(SHA256.HashData(file));
    }
}
