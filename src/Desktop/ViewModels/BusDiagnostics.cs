using Knx.Application;
using Knx.Core.Contracts;

namespace Knx.ViewModels;

public sealed partial class MonitorViewModel
{
    public bool IsBus => !IsGroup;
    public string[] Types { get; } = ["全部帧型", "L_Data.ind", "L_Data.req", "L_Data.con", "原始数据帧", "原始短帧", "异常帧"];
    public string[] Acks { get; } = ["全部确认", "链路肯定", "链路否定", "ACK", "NAK", "BUSY", "NAK + BUSY", "不适用", "接口未提供", "解析失败"];
    public string[] Repeats { get; } = ["全部重复标志", "是", "否", "可信度受限", "不适用", "接口未提供", "解析失败"];
    private string _type = "全部帧型", _ack = "全部确认", _repeat = "全部重复标志";
    private bool _errorsOnly;
    public string Type { get => _type; set { if (value != null && Set(ref _type, value)) ApplyFilter(); } }
    public string Ack { get => _ack; set { if (value != null && Set(ref _ack, value)) ApplyFilter(); } }
    public string Repeat { get => _repeat; set { if (value != null && Set(ref _repeat, value)) ApplyFilter(); } }
    public bool ErrorsOnly { get => _errorsOnly; set { if (Set(ref _errorsOnly, value)) ApplyFilter(); } }
    private void ClearBusFilter() => (_type, _ack, _repeat, _errorsOnly) = (Types[0], Acks[0], Repeats[0], false);

    private readonly ColumnOption[] _extra =
    [
        new("方向", "Direction", 100), new("时间差", "Delta", 116), new("会话", "SessionId", 310),
        new("地址类型", "AddressType", 120), new("优先级", "Priority", 110), new("路由", "Hop", 94),
        new("服务", "Service", 102), new("链路确认", "LinkResult", 110), new("物理确认", "PhysicalAck", 124)
    ];
    private readonly ColumnOption[] _standard;
    public bool Expanded
    {
        get => field;
        set
        {
            if (!IsBus || !Set(ref field, value)) return;
            Columns = value ? [.. _standard[..2], .. _extra[..2], .. _standard[2..], .. _extra[2..]] : _standard;
            Notify(nameof(Columns));
        }
    }

    public string Statistics => $"解析异常 {Buffer.ParseFailures} · 链路否定 {Buffer.NegativeLinks} · " +
        $"NAK/忙 {Buffer.NegativeBus} · 重复标志 {Buffer.Repeats} · 直接分发丢弃 0";
    public string CapabilitiesText
    {
        get
        {
            if (_workspace.Current is not { } s) return "无当前会话";
            static string Show(Support value) => value switch { Support.Yes => "支持", Support.No => "不支持", _ => "未知" };
            var c = s.Capabilities;
            return $"{s.Snapshot} · {s.SessionId}\n{s.Evidence}\n链路 {Show(c.LinkFrames)} · 原始帧 {Show(c.RawBusFrames)} · 并行 {Show(c.ParallelViews)}\n" +
                $"重复 {Show(c.RepeatInfo)} · 链路确认 {Show(c.LinkConfirmation)} · 物理确认 {Show(c.BusAck)} · 错误 {Show(c.ErrorInfo)}\n" +
                $"需独占 {Show(c.ExclusiveRequired)} · 恢复 {Show(c.CanRestoreMode)} · 读取 {Show(c.GroupRead)} · 写入 {Show(c.GroupWrite)}";
        }
    }

    public string ProtocolEvidence
    {
        get
        {
            if (_workspace is not OnlineWorkspace online) return "原始证据仅供诊断，离线和历史实发 0。";
            var events = online.Protocol.Snapshot();
            var ack = events.LastOrDefault(e => e.ProtocolAck.HasValue);
            var error = events.LastOrDefault(e => e.Error);
            var result = ack?.ProtocolAck switch { true => "肯定", false => "否定", _ => "" };
            var status = events.LastOrDefault(e => e.Description.StartsWith("Routing Busy", StringComparison.Ordinal));
            return $"本会话协议异常 {online.Protocol.Errors} · {error?.Description ?? "未见错误"}\n" +
                $"{status?.Description} 最近协议应答 {ack?.Description ?? "未提供"} {result} · 不与所选行自动关联。发送结果见群组页，设备反馈需独立报文。";
        }
    }
}
