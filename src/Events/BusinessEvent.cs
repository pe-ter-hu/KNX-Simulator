using System.Collections.Immutable;
using System.Globalization;

namespace Knx.Events;

// 应用层契约 v1。没有协议字节、发送许可和设备事务引用。
public enum EventSource { 虚拟设备 }
public enum EventKind { 控制请求, 主动输入, 模拟读取, 处理结果, 当前状态, 模拟反馈, 读取响应, 回环拦截, 故障变化 }
public enum Quality { 正常, 过渡中, 重复, 无响应, 超时, 离线, 错误反馈, 不一致, 已取消, 已拦截 }
public enum ValueKind { 开关, 数值, 枚举, 相对步码, RGB }

public readonly record struct PointValue(ValueKind Kind, decimal Number)
{
    public override string ToString() => Kind switch
    {
        ValueKind.开关 => Number == 1 ? "开 / 1" : "关 / 0",
        ValueKind.RGB => $"#{(int)Number:X6}",
        _ => Number.ToString("0.####", CultureInfo.InvariantCulture)
    };
}

public sealed record ProjectVersion(Guid Id, long Revision);
public sealed record GroupReference(Guid Id, string Address, string Dpt);
public sealed record ProjectView(ProjectVersion Version, ImmutableDictionary<Guid, GroupReference> Groups);
public readonly record struct EventId(Guid Run, long Sequence);
public sealed record CaptureReference(Guid Session, ulong Sequence);
public sealed record BusinessEvent(EventId Id, Guid Correlation, EventId? Cause, EventSource Source,
    DateTimeOffset Time, long ElapsedMs, ProjectVersion? Project, Guid DeviceId, string Device,
    string VirtualAddress, Guid ObjectId, int ObjectNumber, string ObjectName, string Group,
    string Dpt, PointValue? Value, EventKind Kind, Quality Quality, CaptureReference? Capture = null)
{
    public string Target => $"{Device} · {VirtualAddress}";
    public string Point => $"{ObjectNumber} · {ObjectName}";
    public string Trace => $"运行 {Id.Run:N}  序号 {Id.Sequence}  因果 {Cause?.Sequence.ToString() ?? "起点"}  关联 {Correlation:N}";
    public string Details => $"{Trace}\n{(Project == null ? "独立模拟" : $"工程 {Project.Id:N} r{Project.Revision}")}" +
        $"  设备 {DeviceId:N}  对象 {ObjectId:N}  模拟时间 +{ElapsedMs} ms";
}

// 只拉取，不注册回调。每次启动分配新收件箱，停止丢弃尚未交给观察者的事件并计数。
public interface IBusinessEvents
{
    Guid Run { get; }
    int Pending { get; }
    long Lost { get; }
    bool TryRead(out BusinessEvent? item);
}
