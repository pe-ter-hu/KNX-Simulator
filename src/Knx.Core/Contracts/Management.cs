using System.Collections.Immutable;

namespace Knx.Core.Contracts;

public enum ManagementService { 个体检查, 编程识别, 地址占用, 地址写入, 身份回读 }
public enum ManagementSource { 未核实, 事务模拟, 实物 }
public sealed record ManagementAbility(ManagementService Service, Support Supported, string Evidence);
public sealed record ManagementProfile(ManagementSource Source, string Interface, ushort LocalAddress,
    uint Revision, string DeviceIdentity, ImmutableArray<ManagementAbility> Services)
{
    public bool Supports(ManagementService service)
    {
        if (!Enum.IsDefined(service) || Services.IsDefaultOrEmpty) return false;
        var matches = Services.Where(x => x.Service == service).ToArray();
        return matches is [{ Supported:Support.Yes } entry] && !string.IsNullOrWhiteSpace(entry.Evidence);
    }
}

// 仅描述带完整关联信息的事务测试输入。不是 cEMI 格式，禁止从中合成物理捕获。
public sealed record ManagementRequest(Guid Operation, Guid Challenge, Guid Session, Guid Project, long Revision,
    Guid Device, string Interface, string Identity, ManagementService Service, int Phase,
    ushort Address, ushort Destination);
public sealed record ManagementReply(ManagementRequest Request, ushort Source, ushort Recipient,
    string Identity, int Responders, bool Complete, bool Programming, bool Vacant);

// 当前只有合成测试适配器实现。正式 IP、USB 适配器均不具备此契约。
public interface IManagementFixture : ILinkAdapter
{
    ManagementProfile Profile { get; }
    // 最终领取前只核对模拟替身当前状态，不得发送、刷新许可或变更目标。
    bool StillUnique(string identity,ushort original,ushort destination);
}

// 批次结束是模拟适配器对本请求全部输出的显式边界，不是接口发送确认或某条应答的 Complete。
internal readonly record struct LinkInput(Capture? Capture, ManagementReply? Reply,
    ManagementRequest? BatchEnd = null);
