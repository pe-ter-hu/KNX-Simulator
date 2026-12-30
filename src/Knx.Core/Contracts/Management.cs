using System.Collections.Immutable;

namespace Knx.Core.Contracts;

public enum ManagementService { 个体检查, 编程识别, 地址占用, 地址写入, 身份回读, 属性读取, 序列定位 }
public enum ManagementSource { 未核实, 事务模拟, 实物, 协议回环 }
public sealed record ManagementAbility(ManagementService Service, Support Supported, string Evidence);
public sealed record ManagementProfile(ManagementSource Source, string Interface, ushort LocalAddress,
    uint Revision, string DeviceIdentity, ImmutableArray<ManagementAbility> Services)
{
    // 链路协商只能提供接口上下文，不能证明终端管理权限。
    public static ManagementProfile Passive(string id,ushort local,string reason,bool routing=false) =>
        new(ManagementSource.未核实,id,local,1,"",Enum.GetValues<ManagementService>()
            .Select(x=>new ManagementAbility(x,routing?Support.No:Support.Unknown,reason)).ToImmutableArray());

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

// 仅适用于不连接任何物理驱动的协议测试端。接收必须用原 LinkStream.Deliver，不能投递合成批次。
public interface IManagementReadLoop : ILinkAdapter
{
    // 本机字节演算与链路发送分离，任何生产接口均不能代收此调用。
    Task EvaluateReadOnlyAsync(AuthorizedFrame sample,CancellationToken token);
    ManagementProfile Profile { get; }
}
