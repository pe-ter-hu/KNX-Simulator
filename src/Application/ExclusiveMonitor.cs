using Knx.Core.Contracts;

namespace Knx.Application;

// 仅经验证的提供方可实现。打开前核实原接口身份，释放（包括打开失败）须复原硬件，
// 复原失败必须抛错，禁止继续申请链路。现有三个产品适配器均未声明此能力。
public interface IExclusiveProvider : ILinkProvider
{
    ILinkAdapter CreateMonitor(LinkOptions options, Session previousLink);
}

public sealed partial class OnlineWorkspace
{
    private TaskCompletionSource? _switch;
    private Session? _returnLink;
    private bool _restoreGroup;
    public string ModeNotice { get; private set; } = "";

    public bool CanEnterExclusive => provider is IExclusiveProvider && Current is
    {
        Mode: Mode.Link, Origin: Origin.Online, Evidence.Length: > 0,
        Capabilities: { LinkFrames: Support.Yes, RawBusFrames: Support.Yes,
            ExclusiveRequired: Support.No, CanRestoreMode: Support.Yes }
    };

    // 确认框关闭时再次检查会话。先收回发送入口，再由原维护循环排空、释放和重开。
    public bool RequestMode(Session expected, Mode target, bool confirmed)
    {
        lock (_state)
        {
            if (!confirmed || _closing || _switch == null || !ReferenceEquals(Current, expected) ||
                target == expected.Mode || _send.CurrentCount == 0 ||
                (target == Mode.BusMonitor ? !CanEnterExclusive : target != Mode.Link || _returnLink == null))
                return false;
            if (target == Mode.BusMonitor)
            {
                _returnLink = expected;
                _restoreGroup = Group.Recording;
            }
            ModeNotice = target == Mode.Link ? "正在恢复链路" : "正在切换独占";
            _status = new(ConnectionState.识别能力, ModeNotice);
            return _switch.TrySetResult();
        }
    }

    private static void CheckMode(LinkProfile profile, Session link, Mode target)
    {
        if (profile.Id != link.InterfaceId || string.IsNullOrWhiteSpace(profile.Evidence))
            throw new IOException("接口身份或能力证据不符。");
        if (target == Mode.BusMonitor)
        {
            if (profile.Capabilities is not { RawBusFrames: Support.Yes, ExclusiveRequired: Support.Yes,
                CanRestoreMode: Support.Yes, GroupReceive: Support.No, ParallelViews: Support.No,
                GroupRead: Support.No, GroupWrite: Support.No })
                throw new IOException("未确认独占只听及恢复能力。");
        }
        else if (profile.Capabilities is not { LinkFrames: Support.Yes, ExclusiveRequired: Support.No })
            throw new IOException("未确认已恢复链路模式。");
    }
}
