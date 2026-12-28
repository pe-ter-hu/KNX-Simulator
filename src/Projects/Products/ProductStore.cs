using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Knx.Projects;

public sealed record ProductPin(Guid Project, Guid Device, ProductKey Key, string Fingerprint, string Model, string Links);
internal sealed record ProductData(ImmutableArray<ProductEntry> Entries, ImmutableArray<ProductProgram> Programs,
    ImmutableArray<ProductPin> Pins)
{
    internal static readonly ProductData Empty = new([],[],[]);

    internal void Check()
    {
        static bool Digest(string? s) => s is {Length:64} && s.All(char.IsAsciiHexDigit);
        if (Entries.IsDefault || Programs.IsDefault || Pins.IsDefault || Entries.Length > 20000 ||
            Programs.Any(a => a == null || !Digest(a.Hash) || !Digest(a.Compatibility) || a.Fields.IsDefault ||
                a.Fields.Any(f => f == null || string.IsNullOrEmpty(f.Id)) ||
                a.Fields.DistinctBy(f => f.Id).Count() != a.Fields.Length ||
                !Digest(a.SourceHash) || ProductEvidence.Program(a) != a.Hash))
            throw new InvalidDataException("产品静态字段或应用证据不符。旧库缺少证据时请保留原件并由原包重新入库。");
        var apps = Programs.Select(a => a.Hash).ToHashSet();
        var keys = new Dictionary<ProductKey,string>();
        var devices = new HashSet<(Guid,Guid)>();
        if (apps.Count != Programs.Length) throw new InvalidDataException("应用重复。");
        foreach (var e in Entries)
        {
            if (e == null || e.Key is not { } k || new[]{k.Product,k.Maker,k.Hardware,k.HardwareVersion,k.Assignment,k.Application}
                .Any(string.IsNullOrWhiteSpace) || !ImportEvidence.Version(e.RawVersion,out var v) || k.Version != v ||
                !Digest(e.HardwareHash) || !Digest(e.ProductHash) || !Digest(e.PairHash) ||
                e.Mapping == null || !Digest(e.Mapping.Structure) || ProductEvidence.Definition(e) != e.Fingerprint ||
                !Digest(e.Fingerprint) || !Digest(e.Digest) || !apps.Contains(e.ProgramHash) || !keys.TryAdd(k,e.Fingerprint))
                throw new InvalidDataException("产品身份、版本或应用证据异常。");
        }
        if (!apps.SetEquals(Entries.Select(e => e.ProgramHash)) ||
            Entries.GroupBy(e => (e.Key.Maker,e.Key.Application)).Any(g => g.DistinctBy(e => e.ProgramHash).Skip(1).Any()) ||
            Entries.GroupBy(e => (e.Key.Maker,e.Key.Assignment)).Any(g => g.DistinctBy(e => (e.Key.Hardware,e.Key.Application,e.PairHash)).Skip(1).Any()) ||
            Entries.GroupBy(e => (e.Key.Maker,e.Key.Product)).Any(g => g.DistinctBy(e => (e.Key.Hardware,e.ProductHash)).Skip(1).Any()) ||
            Entries.GroupBy(e => (e.Key.Maker,e.Key.Hardware)).Any(g => g.DistinctBy(e => e.HardwareHash).Skip(1).Any()))
            throw new InvalidDataException("应用、产品或硬件映射内容冲突。");
        var restricted = Entries.Where(e => e.Limit.Length != 0).Select(e=>e.Key).ToHashSet();
        foreach (var pin in Pins)
            if (pin == null || pin.Project == Guid.Empty || pin.Device == Guid.Empty || pin.Key == null ||
                !devices.Add((pin.Project,pin.Device)) || !Digest(pin.Links) || !Digest(pin.Fingerprint) ||
                restricted.Contains(pin.Key) || keys.GetValueOrDefault(pin.Key) != pin.Fingerprint)
                throw new InvalidDataException("绑定指向缺失或冲突版本。");
    }
}

internal static class ProductStore
{
    private const int Max = 64 * 1024 * 1024;
    private sealed record Envelope(int Version, string Digest, JsonElement Data);
    private sealed record CatalogOnly(ImmutableArray<ProductEntry> Entries, ImmutableArray<ProductProgram> Programs);
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, MaxDepth = 15
    };
    internal static string Stamp(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static byte[] Bytes(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > Max) throw new InvalidDataException("产品库超过 64 MiB。");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    internal static ProductData Decode(byte[] bytes, out bool migrate)
    {
        try
        {
            var file = JsonSerializer.Deserialize<Envelope>(bytes,Options);
            if (file == null || file.Version is not (1 or 2) ||
                file.Digest != Stamp(Encoding.UTF8.GetBytes(file.Data.GetRawText())))
                throw new InvalidDataException("未知产品库版本或摘要不符。");
            migrate = file.Version == 1;
            ProductData? data;
            if (migrate)
            {
                var old = file.Data.Deserialize<CatalogOnly>(Options) ?? throw new InvalidDataException("旧产品库为空。");
                data = new(old.Entries,old.Programs,[]);
            }
            else data = file.Data.Deserialize<ProductData>(Options);
            if (data == null) throw new InvalidDataException("产品库内容为空。");
            data.Check();
            return data;
        }
        catch (JsonException ex) { throw new InvalidDataException("产品库结构损坏。",ex); }
    }

    internal static void Write(string path, ProductData data, string expected, bool repair, CancellationToken token)
    {
        data.Check();
        var element = JsonSerializer.SerializeToElement(data,Options);
        byte[] next = JsonSerializer.SerializeToUtf8Bytes(new Envelope(2,Stamp(Encoding.UTF8.GetBytes(element.GetRawText())),element),Options);
        if (next.Length > Max) throw new InvalidDataException("产品库超出容量。");
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        using var guard = new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        var previous = File.Exists(path) ? Bytes(path) : null;
        if ((previous == null ? "" : Stamp(previous)) != expected) throw new IOException("产品库已变化，请重新载入并预览。");
        string backup = path+".bak";
        if (previous != null)
        {
            if (previous.AsSpan().SequenceEqual(next)) return;
            if (repair) backup = path+"."+Guid.NewGuid().ToString("N")+".damaged";
            else
            {
                Decode(previous,out bool migrate);
                if (migrate)
                {
                    var legacy = path+".v1.bak";
                    if (!File.Exists(legacy)) Atomic(legacy,previous,null,token);
                    else if (!Bytes(legacy).AsSpan().SequenceEqual(previous)) throw new IOException("已有不同迁移备份。");
                }
            }
        }
        Atomic(path,next,previous == null ? null : backup,token);
    }

    internal static void Atomic(string path, byte[] bytes, string? backup, CancellationToken token)
    {
        string tmp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            var check = Bytes(tmp);
            if (!check.AsSpan().SequenceEqual(bytes)) throw new IOException("回读校验失败。");
            Decode(check,out _);
            token.ThrowIfCancellationRequested();
            if (backup == null) File.Move(tmp,path);
            else File.Replace(tmp,path,backup);
        }
        finally { File.Delete(tmp); }
    }
}
