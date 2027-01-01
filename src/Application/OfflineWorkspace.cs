using System.Diagnostics;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Application;

public sealed record DropRange(string Stage, ulong First, ulong Last, DateTimeOffset Time);

// 所有操作串行执行。按用户要求提取有限批次，批内完成捕获和分发后再通知视图。
// 没有在线适配器、物理发送端、重连、历史命令队列或真实设备恢复目标。
public sealed class OfflineWorkspace(ISampleSource source, int historyCapacity = 10_000, int inputCapacity = 64) : IMonitorWorkspace
{
    private readonly Dictionary<ushort, string> _overrides = [];
    private readonly int _capacity = inputCapacity > 0 ? inputCapacity : throw new ArgumentOutOfRangeException(nameof(inputCapacity));
    private readonly List<DropRange> _loss = [];
    private IReadOnlyList<Sample> _inputs = [];
    // null 表示没有前序 L。false 表示前序 L 有效，但未启用样例索引。
    private bool? _returnLinkWithIndex;
    private int _cursor;

    public ProjectSession Projects { get; } = new();
    internal long SessionRevision { get; private set; }
    public Session? Current { get; private set; }
    public Mode? LastMode { get; private set; }
    public bool WithIndex { get; private set; }
    public MonitorBuffer Group { get; private set; } = new(MonitorKind.Group, historyCapacity);
    public MonitorBuffer Bus { get; private set; } = new(MonitorKind.Bus, historyCapacity);
    public int Remaining => _inputs.Count - _cursor;
    public int Received => Rx + Tx;
    public int Rx { get; private set; }
    public int Tx { get; private set; }
    public long Dropped { get; private set; }
    public IReadOnlyList<DropRange> Loss => _loss;
    public string Message { get; private set; } = "请选择离线输入并载入会话。";
    public string SendRestriction => Current == null ? "未连接，禁止发送。" :
        Current.Mode == Mode.BusMonitor ? "离线模拟独占，禁止发送。" : "离线来源没有物理发送通道。";

    public bool Open(Mode mode, bool withIndex, bool confirmed)
    {
        // 拒绝未获确认的独占或会替换已有记录的载入。取消不能移动游标或中断原会话。
        if (!confirmed && (mode == Mode.BusMonitor || Group.Count != 0 || Bus.Count != 0 || Current != null))
            return false;
        IReadOnlyList<Sample> next;
        try
        {
            next = source.Load(mode, withIndex);
            if (next.Count == 0) throw new InvalidDataException("没有可用输入。");
        }
        catch (Exception error) when (error is InvalidDataException or IOException or FormatException or ArgumentException)
        {
            End();
            Message = $"载入失败，已返回未连接。{error.Message}";
            return false;
        }

        using var change=Projects.ChangingContext();
        // 只有成功载入后才切换。R → R 沿用最初的 L 配置，不复用任何旧会话或记录。
        _returnLinkWithIndex = (mode, Current?.Mode) switch
        {
            (Mode.BusMonitor, Mode.Link) => WithIndex,
            (Mode.BusMonitor, Mode.BusMonitor) => _returnLinkWithIndex,
            _ => null
        };
        LastMode = mode;
        ++SessionRevision;
        Current = new(mode == Mode.Link ? "L" : "R", Guid.NewGuid(), Origin.Offline, mode,
            1, Capabilities.ForSample(mode));
        WithIndex = withIndex;
        _overrides.Clear();
        _inputs = next;
        Bus.FinishInput();
        Rx = Tx = _cursor = 0;
        Dropped = 0;
        _loss.Clear();
        Group = new(MonitorKind.Group, historyCapacity);
        Bus = new(MonitorKind.Bus, historyCapacity);
        Bus.WatchInput(Current, () => Dropped);
        Message = "请先在需要的页签开始记录，再逐条输入或输入剩余。";
        return true;
    }

    public void ExitExclusive()
    {
        if (Current?.Mode != Mode.BusMonitor) return;
        if (_returnLinkWithIndex is bool withIndex) Open(Mode.Link, withIndex, true);
        else End();
    }

    public void End()
    {
        using var change=Projects.ChangingContext();
        Bus.FinishInput();
        ++SessionRevision;
        Current = null;
        _returnLinkWithIndex = null;
        _inputs = [];
        _cursor = 0;
        _overrides.Clear();
        Group.SetRecording(false);
        Bus.SetRecording(false);
        Message = "未连接。保留上一会话的计数和记录。";
    }

    public bool CanRecord(MonitorKind monitor) => Current?.Capabilities is { } cap &&
        (monitor == MonitorKind.Group
            ? cap.GroupReceive == Support.Yes && cap.ParallelViews == Support.Yes
            : cap.LinkFrames == Support.Yes || cap.RawBusFrames == Support.Yes);

    public void Record(MonitorKind monitor, bool enabled)
    {
        if (enabled && !CanRecord(monitor)) return;
        (monitor == MonitorKind.Group ? Group : Bus).SetRecording(enabled);
    }

    public bool SetSampleDpt(MonitorRecord row, string? manual)
    {
        if ((manual != null && GroupDpt.Bits(manual) == null) || row.Monitor != MonitorKind.Group ||
            !row.Frame.IsGroup || !ReferenceEquals(row.Capture.Session, Current) || Group.Paused ||
            !Group.Contains(row.Capture.Key) || row.Frame.Destination.Value is not ushort target) return false;
        if (manual == null) _overrides.Remove(target);
        else _overrides[target] = manual;
        Group.Reinterpret(row.Capture.Session, target, manual);
        return true;
    }

    // 请求必须携带发起时的会话及快照，迟到的操作不推进新会话。
    public bool Advance(Session expected, int count)
    {
        if (Current is not { Origin: Origin.Offline } session || expected != session || count <= 0 || Remaining == 0)
            return false;

        int end = _cursor + Math.Min(count, Remaining);
        var queue = new Queue<Capture>(Math.Min(_capacity, end - _cursor));
        while (_cursor < end)
        {
            var input = _inputs[_cursor++];
            var capture = new Capture(session, (ulong)_cursor, input, DateTimeOffset.Now,
                Stopwatch.GetTimestamp(), $"本机/{Environment.ProcessId}", Stopwatch.Frequency);
            if (input.Direction == Direction.TX) Tx++;
            else Rx++;
            if (queue.Count < _capacity) queue.Enqueue(capture);
            else
            {
                Dropped++;
                if (_loss.Count > 0 && _loss[^1].Last + 1 == capture.Sequence)
                    _loss[^1] = _loss[^1] with { Last = capture.Sequence };
                else _loss.Add(new("离线入队", capture.Sequence, capture.Sequence, capture.CapturedAt));
            }
        }
        // 单消费者同步分发，无第二级排队，界面不参与该循环。
        while (queue.TryDequeue(out var captured))
        {
            var frame = SampleDecoder.Decode(captured);
            // 两页共享原始帧。总线只保存样例自身的解释，群组手选只影响群组记录。
            var index = Projects.Current.Index;
            var original = index == null ? SampleInterpretation.From(frame, WithIndex) :
                SampleInterpretation.FromIndex(frame, index);
            Bus.Append(frame, original);
            if (frame.IsGroup && Group.Recording)
            {
                var groupInfo = frame.Destination.Value is ushort target && _overrides.TryGetValue(target, out var dpt)
                    ? original.ForGroup(frame, dpt, "") : original;
                Group.Append(frame, groupInfo);
            }
        }
        Message = Remaining == 0 ? "本段输入结束。可重新载入或切换样例。" : "按输入顺序记录。停止期间的数据不补录。";
        return true;
    }
}
