using System.Collections.Frozen;

namespace Knx.Diagnostics;

// 仅接收内存中的解释快照。按物理地址和组地址分表，不能用同值的另一类地址补全。
public sealed record GroupDetail(string Objects, string Evidence, string Problem, string Display);
public sealed record ProjectTag(string Name, string Revision, string Source, string Target, GroupDetail? Detail);

public sealed class GroupIndex(string revision, IReadOnlyDictionary<ushort, string> sources,
    IReadOnlyDictionary<ushort, string> targets, IReadOnlyDictionary<ushort, string> candidates,
    string? projectName = null, IReadOnlyDictionary<ushort, GroupDetail>? details = null)
{
    private readonly FrozenDictionary<ushort, string> _sources = sources.ToFrozenDictionary();
    private readonly FrozenDictionary<ushort, string> _targets = targets.ToFrozenDictionary();
    private readonly FrozenDictionary<ushort, string> _dpts = candidates.ToFrozenDictionary();
    private readonly FrozenDictionary<ushort, GroupDetail>? _details = details?.ToFrozenDictionary();
    public string? ProjectName { get; } = projectName;
    public GroupDetail? Detail(ushort address) => _details?.GetValueOrDefault(address);
    public string Revision { get; } = revision;
    public string Source(ushort address) => _sources.GetValueOrDefault(address, "—");
    public string Target(ushort address) => _targets.GetValueOrDefault(address, "—");
    public string Candidates(ushort address) => _dpts.GetValueOrDefault(address, "");

    internal static GroupIndex Sample { get; } = new("L/R 样例 1",
        new Dictionary<ushort, string> { [0x1101] = "墙面面板", [0x1102] = "执行器", [0x1103] = "调光面板", [0x110A] = "本地接口" },
        new Dictionary<ushort, string> { [0x0A03] = "走廊开关", [0x0A04] = "走廊亮度", [0x0A09] = "走廊状态" },
        new Dictionary<ushort, string>());
}
