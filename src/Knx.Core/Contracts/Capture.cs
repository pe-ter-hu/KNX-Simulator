using System.Collections.Immutable;

namespace Knx.Core.Contracts;

public enum Origin { Offline, Replay, Online }
public enum Mode { Link, BusMonitor }
public enum RawFormat { cEMI, TP1, KnxNetIp, UsbHid }
public enum Direction { Unknown, RX, TX }
public enum Support { Unknown, No, Yes }

// 快照描述本会话能提供的证据。不能从某一条报文反推接口能力。
public sealed record Capabilities(
    Support LinkFrames, Support RawBusFrames, Support GroupReceive, Support ParallelViews,
    Support ExclusiveRequired, Support RepeatInfo, Support LinkConfirmation, Support BusAck,
    Support ErrorInfo, Support GroupRead, Support GroupWrite, Support CanRestoreMode)
{
    public ManagementProfile? Management { get; init; }
    public static Capabilities ForSample(Mode mode) => mode switch
    {
        Mode.Link => new(Yes, No, Yes, Yes, No, Yes, Yes, No, No, No, No, No),
        Mode.BusMonitor => new(No, Yes, No, No, Yes, Yes, No, Yes, No, No, No, No),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private const Support Yes = Support.Yes, No = Support.No;
}

public sealed record Session(string InterfaceId, Guid SessionId, Origin Origin, Mode Mode,
    uint CapabilityRevision, Capabilities Capabilities)
{
    public string Evidence { get; init; } = "";
    public string Snapshot => $"{InterfaceId}/{CapabilityRevision}";
}

public sealed record Sample(string InputId, int OriginalSequence, int RelativeMs, Direction Direction,
    RawFormat Format, ImmutableArray<byte> Bytes, string ManualDpt, string ProjectDpts, string CorrelationId);

public interface ISampleSource
{
    IReadOnlyList<Sample> Load(Mode mode, bool withIndex);
}

public readonly record struct CaptureKey(string InterfaceId, Guid SessionId, ulong Sequence);

public sealed record Capture(Session Session, ulong Sequence, Sample Input, DateTimeOffset CapturedAt,
    long T0, string ClockId, long Frequency)
{
    public int LinkOffset { get; init; }
    public int LinkLength { get; init; } = Input.Bytes.Length;
    public CaptureKey Key => new(Session.InterfaceId, Session.SessionId, Sequence);
    public int RawLength => Input.Bytes.Length;
    public TimeSpan OriginalTime => TimeSpan.FromHours(10) + TimeSpan.FromMilliseconds(Input.RelativeMs);
}
