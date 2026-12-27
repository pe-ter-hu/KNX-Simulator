using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Knx.Core;
using Knx.Core.Contracts;

namespace Knx.Diagnostics;

// 点击导出时固定留存集、解释及筛选条件。文件选择、查询、序列化均在缓存锁之外。
public sealed record GroupSnapshot(DateTimeOffset Taken, RecordFilter? Filter, bool Paused,
    long Appended, long Errors, long Overwritten, IReadOnlyList<MonitorRecord> Retained)
{
    public IEnumerable<MonitorRecord> Rows => Filter == null ? Retained : Retained.Where(Filter.Matches);

    public Task<int> SaveAsync(string path, CancellationToken token = default) => Task.Run(async () =>
    {
        string destination = Path.GetFullPath(path);
        bool csv = Path.GetExtension(destination).Equals(".csv", StringComparison.OrdinalIgnoreCase);
        if (!csv && !Path.GetExtension(destination).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 .csv 或 .json 文件。");
        string temp = Path.Combine(Path.GetDirectoryName(destination)!, $".knx-{Guid.NewGuid():N}.tmp");
        int count;
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                count = await WriteAsync(output, csv, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp, destination, true);
            return count;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }, token);

    // 共享字段定义。JSON 保留原文及快照元数据，CSV 对公式前缀作文本转义。
    public async Task<int> WriteAsync(Stream output, bool csv, CancellationToken token = default)
    {
        int count = 0;
        if (csv)
        {
            await using var text = new StreamWriter(output, new UTF8Encoding(true), 65536, leaveOpen: true);
            await text.WriteLineAsync(string.Join(",", Headings).AsMemory(), token).ConfigureAwait(false);
            foreach (var row in Rows)
            {
                token.ThrowIfCancellationRequested();
                string line = string.Join(",", Values(row).Select(Quote));
                await text.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
                count++;
            }
            await text.FlushAsync(token).ConfigureAwait(false);
            return count;
        }

        await using var writer = new Utf8JsonWriter(output, new JsonWriterOptions
            { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = true });
        writer.WriteStartObject();
        writer.WriteString("格式", "KNX 群组快照 1");
        writer.WriteString("截取时间", Taken);
        writer.WriteString("导出范围", Filter == null ? "全部留存" : "筛选结果");
        writer.WriteBoolean("画面暂停", Paused);
        writer.WriteNumber("累计追加", Appended);
        writer.WriteNumber("追加时异常", Errors);
        writer.WriteNumber("覆盖", Overwritten);
        writer.WriteNumber("留存", Retained.Count);
        if (Filter != null)
        {
            writer.WriteStartObject("筛选");
            writer.WriteString("地址", Filter.Address);
            writer.WriteString("服务", Filter.Service);
            writer.WriteString("方向", Filter.Direction);
            writer.WriteString("关键字", Filter.Keyword);
            writer.WriteEndObject();
        }
        writer.WriteStartArray("记录");
        foreach (var row in Rows)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            var fields = Values(row);
            for (int i = 0; i < fields.Length; i++) writer.WriteString(Headings[i], fields[i]);
            writer.WriteEndObject();
            count++;
            if (writer.BytesPending >= 65536) await writer.FlushAsync(token).ConfigureAwait(false);
        }
        writer.WriteEndArray();
        writer.WriteNumber("导出条数", count);
        writer.WriteEndObject();
        await writer.FlushAsync(token).ConfigureAwait(false);
        return count;
    }

    private static string Quote(string value)
    {
        var start = value.AsSpan().TrimStart();
        if (value is ['\t' or '\r' or '\n', ..] || start is ['=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠', ..])
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static readonly string[] Headings =
    [
        "会话", "接口", "序号", "来源", "模式", "能力修订", "输入编号", "原序号", "原相对毫秒", "捕获时间",
        "时钟", "频率", "T0", "T1", "与上条间隔毫秒", "方向", "帧类型", "服务", "源地址", "源名称",
        "目标组地址", "目标名称", "优先级", "路由计数", "重复", "APDU", "原始值", "语义位宽", "DPT", "DPT来源",
        "索引版本", "索引候选", "索引差异", "解析值", "解释诊断", "追加时诊断", "备注", "关联号", "链路确认", "物理ACK",
        "帧解析", "源状态", "目标状态", "优先级状态", "路由状态", "重复状态", "链路确认状态", "物理ACK状态",
        "原始格式", "实收长度", "链路偏移", "链路长度", "声明长度", "控制偏移", "原始HEX", "帧错误", "原因", "本机写入DPT",
        "工程名称", "工程组址", "关联对象", "候选来源", "索引异常"
    ];

    private static string[] Values(MonitorRecord r)
    {
        var f = r.Frame;
        var info = r.Interpretation;
        ProjectLabels.Validate(info.Project);
        if (info.Project != null) ProjectLabels.ValidateField(info.Candidates, "工程候选");
        var c = r.Capture;
        var input = c.Input;
        var session = c.Session;
        bool online = r.Original.Session.Origin == Origin.Online;
        // 在线 Sample 的两个零是占位。直接在线导出保持原格式，回放另报原始捕获序号。
        string originalSequence = online
            ? r.Historical == null ? "" : Number(r.Original.Sequence)
            : Number(input.OriginalSequence);
        static string Number(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        string[] fields =
        [
            session.SessionId.ToString(), session.InterfaceId, Number(c.Sequence), session.Origin.ToString(), session.Mode.ToString(),
            Number(session.CapabilityRevision), input.InputId, originalSequence,
            online ? "" : Number(input.RelativeMs), c.CapturedAt.ToString("O", CultureInfo.InvariantCulture),
            c.ClockId, Number(c.Frequency), Number(c.T0), Number(f.T1), Number(r.PreviousGap?.TotalMilliseconds),
            input.Direction.ToString(), r.FrameType, f.Service.ToString(), r.Source, info.SourceName, r.Target, info.TargetName,
            f.Priority.Text, f.HopCount.Text, r.Repeat, Frame.Hex(f.Apdu), GroupDpt.RawValue(f),
            f.Service == Service.组读 || info.Issue != "" ? "" : Number(GroupDpt.Bits(info.Dpt)),
            info.Dpt, info.DptSource, info.IndexRevision, info.Candidates, info.Discrepancy, info.Value, info.Issue,
            r.OriginalIssue, info.Note, input.CorrelationId, r.LinkResult, r.PhysicalAck, f.Status.ToString(),
            f.Source.State.ToString(), f.Destination.State.ToString(), f.Priority.State.ToString(), f.HopCount.State.ToString(),
            f.Repeated.State.ToString(), f.LinkConfirmation.State.ToString(), f.BusAck.State.ToString(), input.Format.ToString(),
            Number(c.RawLength), Number(c.LinkOffset), Number(c.LinkLength), Number(f.DeclaredLength), Number(f.ControlOffset),
            f.RawHex, f.Error, f.Reason, info.SentDpt,
            info.Project?.Name ?? "", info.Project?.Detail?.Display ?? "", info.Project?.Detail?.Objects ?? "",
            info.Project?.Detail?.Evidence ?? "", info.Project?.Detail?.Problem ?? ""
        ];
        if (fields.Length != Headings.Length) throw new InvalidDataException("群组记录字段数不一致。");
        return fields;
    }
}
