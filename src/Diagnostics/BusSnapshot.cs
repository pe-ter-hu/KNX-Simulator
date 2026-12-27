using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Knx.Core;
using Knx.Core.Contracts;

namespace Knx.Diagnostics;

// 独立于工作区的历史证据。没有适配器配置、命令、授权对象、工程文件或自由输入的筛选词。
public sealed record BusSnapshot(DateTimeOffset Taken, RecordFilter? Filter, IReadOnlyList<MonitorRecord> Retained)
{
    // 与留存数组同时冻结，不在文件选择或异步写入后重新读取播放进度。
    public bool Incomplete { get; init; }

    public Task<int> SaveAsync(string path, CancellationToken token = default) => Task.Run(() =>
    {
        string destination = Path.GetFullPath(path);
        if (!Path.GetExtension(destination).Equals(".knxbus", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 .knxbus 文件。");
        string temp = Path.Combine(Path.GetDirectoryName(destination)!, $".bus-{Guid.NewGuid():N}.tmp");
        try
        {
            var rows = Retained.Where(row => Filter?.Matches(row) != false).ToArray();
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                BusHistory.Write(file, Taken, rows, Incomplete || Filter != null, token);
            token.ThrowIfCancellationRequested();
            File.Move(temp, destination, true);
            return rows.Length;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }, token);
}

public sealed class BusHistory
{
    private const int Version = 3, MaxRows = 10_000, MaxBlock = 64 * 1024, MaxFile = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        IgnoreReadOnlyProperties = true, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 10, AllowDuplicateProperties = false
    };

    private sealed record Entry(Capture Capture, long T1, TimeSpan? Gap, string Candidates, bool Partial, bool SampleIndex)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ProjectTag? Project { get; init; }
    }
    private BusHistory(DateTimeOffset taken, MonitorRecord[] rows) => (Taken, Rows) = (taken, Array.AsReadOnly(rows));
    public DateTimeOffset Taken { get; }
    public IReadOnlyList<MonitorRecord> Rows { get; }

    private static bool ValidSupport(Capabilities c) =>
        Enum.IsDefined(c.LinkFrames) && Enum.IsDefined(c.RawBusFrames) && Enum.IsDefined(c.GroupReceive) &&
        Enum.IsDefined(c.ParallelViews) && Enum.IsDefined(c.ExclusiveRequired) && Enum.IsDefined(c.RepeatInfo) &&
        Enum.IsDefined(c.LinkConfirmation) && Enum.IsDefined(c.BusAck) && Enum.IsDefined(c.ErrorInfo) &&
        Enum.IsDefined(c.GroupRead) && Enum.IsDefined(c.GroupWrite) && Enum.IsDefined(c.CanRestoreMode);

    private static void Validate(Entry entry)
    {
        var c = entry.Capture;
        var s = c.Session;
        var input = c.Input;
        if (s.SessionId == Guid.Empty || string.IsNullOrWhiteSpace(s.InterfaceId) || s.CapabilityRevision == 0 ||
            s.Origin is not (Origin.Offline or Origin.Online) || !Enum.IsDefined(s.Mode) ||
            !Enum.IsDefined(input.Direction) || !Enum.IsDefined(input.Format) || c.Sequence == 0 ||
            c.Frequency <= 0 || input.RelativeMs < 0 || c.LinkOffset < 0 || c.LinkLength < 0 ||
            c.LinkOffset > c.RawLength - c.LinkLength || c.RawLength > 4096 ||
            s.Mode == Mode.BusMonitor != (input.Format == RawFormat.TP1) ||
            (s.Origin == Origin.Offline && (c.LinkOffset != 0 || c.LinkLength != c.RawLength)) ||
            !ValidSupport(s.Capabilities))
            throw new InvalidDataException("捕获字段、模式或原始范围无效。");
        var tag = entry.Project;
        if (tag != null && (entry.SampleIndex || string.IsNullOrWhiteSpace(tag.Revision)))
            throw new InvalidDataException("历史索引来源冲突。");
        foreach (string text in new[] { s.InterfaceId, s.Evidence, c.ClockId, input.InputId, input.ManualDpt,
            input.ProjectDpts, input.CorrelationId, entry.Candidates,
            tag?.Name ?? "", tag?.Revision ?? "", tag?.Source ?? "", tag?.Target ?? "",
            tag?.Detail?.Objects ?? "", tag?.Detail?.Evidence ?? "", tag?.Detail?.Problem ?? "", tag?.Detail?.Display ?? "" })
            if (text.Length > 1024 || text.Any(char.IsControl) ||
                new[] { "password", "secret", "token=", "key=", "密码", "口令", "密钥" }
                    .Any(key => text.Contains(key, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("元数据含敏感标记、控制字符或过长。");
    }

    internal static void Write(Stream file, DateTimeOffset taken, MonitorRecord[] rows, bool incomplete, CancellationToken token)
    {
        if (rows.Length is 0 or > MaxRows) throw new InvalidDataException("没有可保存的记录或超出一万条。");
        using var hash = SHA256.Create();
        using (var body = new CryptoStream(file, hash, CryptoStreamMode.Write, leaveOpen: true))
        using (var writer = new BinaryWriter(body))
        {
            writer.Write("KNXBUS"u8);
            writer.Write(rows.Any(r => r.Interpretation.Project != null) ? Version : 2);
            writer.Write(taken.UtcTicks);
            writer.Write(rows.Length);
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var entry = new Entry(row.Original, row.Frame.T1, row.PreviousGap, row.Interpretation.Candidates,
                    incomplete || row.PartialHistory, row.Interpretation.IndexRevision == GroupIndex.Sample.Revision)
                    { Project = row.Interpretation.Project };
                Validate(entry);
                var block = JsonSerializer.SerializeToUtf8Bytes(entry, Options);
                if (block.Length > MaxBlock || file.Position + block.Length + 128 > MaxFile)
                    throw new InvalidDataException("记录或文件超出版本上限。");
                writer.Write(block.Length);
                writer.Write(block);
            }
        }
        file.Write(hash.Hash!);
    }

    public static Task<BusHistory> OpenAsync(string path, CancellationToken token = default) => Task.Run(() =>
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is < 54 or > MaxFile) throw new InvalidDataException("文件为空、截断或超过 64 MiB。");
        byte[] data = new byte[(int)file.Length];
        file.ReadExactly(data);
        token.ThrowIfCancellationRequested();
        using var reader = new BinaryReader(new MemoryStream(data, 0, data.Length - 32, false));
        if (!reader.ReadBytes(6).AsSpan().SequenceEqual("KNXBUS"u8)) throw new InvalidDataException("不是总线历史文件。");
        int version = reader.ReadInt32();
        if (version is not (1 or 2 or Version)) throw new InvalidDataException("不支持此历史文件版本。");
        if (!SHA256.HashData(data.AsSpan(0, data.Length - 32)).AsSpan().SequenceEqual(data.AsSpan(data.Length - 32)))
            throw new InvalidDataException("文件校验失败。");
        var taken = new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero);
        int count = reader.ReadInt32();
        if (count is < 1 or > MaxRows) throw new InvalidDataException("记录数无效。");
        var rows = new MonitorRecord[count];
        var seen = new HashSet<Guid>();
        // v1 的 Partial=false 不能排除旧版本截尾。所存单帧仍可复核。
        bool incomplete = version == 1;
        Capture? previous = null;
        for (int i = 0; i < rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            int length = reader.ReadInt32();
            if (length is < 1 or > MaxBlock || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("记录长度无效。");
            var e = JsonSerializer.Deserialize<Entry>(reader.ReadBytes(length), Options)
                ?? throw new InvalidDataException("缺少记录。");
            Validate(e);
            var c = e.Capture;
            if (previous?.Session.SessionId == c.Session.SessionId
                ? previous.Session != c.Session || previous.Sequence >= c.Sequence : !seen.Add(c.Session.SessionId))
                throw new InvalidDataException("原会话、快照或捕获顺序异常。");
            ulong expected = previous?.Session == c.Session ? previous.Sequence + 1 : 1;
            incomplete |= e.Partial || c.Sequence != expected;
            previous = c;
            // 使用原格式与原切片复核路由 TX 和 HID；任何历史声明都不会成为当前会话能力。
            var frame = FrameDecoder.Decode(c) with { T1 = e.T1 };
            var info = SampleInterpretation.From(frame, e.SampleIndex && c.Session.Origin == Origin.Offline);
            if (e.Project is { } tag)
            {
                if (version < 3) throw new InvalidDataException("旧版历史不能包含工程字段。");
                bool target = frame.Destination.State == Availability.已提供;
                info = info with
                {
                    Project = tag with { Detail = target && frame.AddressKind == AddressKind.Group ? tag.Detail : null },
                    IndexRevision = tag.Revision,
                    SourceName = frame.Source.State == Availability.已提供 ? tag.Source : "—",
                    TargetName = target && frame.AddressKind is AddressKind.Group or AddressKind.Individual ? tag.Target : "—"
                };
            }
            if (frame.IsGroup) info = (info with { Candidates = e.Candidates }).Resolve(frame, null);
            rows[i] = new(frame, info, MonitorKind.Bus, e.Gap) { PartialHistory = e.Partial };
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("文件尾有多余数据。");
        if (incomplete)
            for (int i = 0; i < rows.Length; i++) rows[i] = rows[i] with { PartialHistory = true };
        return new BusHistory(taken, rows);
    }, token);
}
