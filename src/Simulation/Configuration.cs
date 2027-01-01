using System.Collections.Immutable;
using System.Globalization;
using Knx.Events;

namespace Knx.Simulation;

public sealed record Configuration(int Version, ProjectVersion? Project, ImmutableArray<Device> Devices)
{
    public static Configuration Empty => new(1, null, []);
    public Configuration Add(Device device) => this with { Devices = Devices.Add(device) };
    public Configuration Remove(Guid id) => this with { Devices = Devices.Remove(Find(id)) };
    public Device Find(Guid id) => Devices.FirstOrDefault(d => d.Id == id) ?? throw new InvalidDataException("设备已删除。");

    public Configuration Replace(Device device)
    {
        var old = Find(device.Id);
        if (old.Kind != device.Kind || !old.Ports.Select(p => p.Id).SequenceEqual(device.Ports.Select(p => p.Id)))
            throw new InvalidDataException("编辑必须保留原设备类型及对象身份。切换类型请新建设备。");
        return this with { Devices = Devices.Replace(old, device) };
    }

    private static bool Address(string? value, bool group)
    {
        static bool Part(string text, int max, out byte n) =>
            byte.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n)
            && n <= max && text == n.ToString(CultureInfo.InvariantCulture);
        return value?.Split(group ? '/' : '.') is [var a, var b, var c] &&
            Part(a, group ? 31 : 15, out var x) && Part(b, group ? 7 : 15, out var y) &&
            Part(c, 255, out var z) && (group ? x + y + z != 0 : z != 0);
    }

    public void Validate(ProjectView? view)
    {
        if (Version != 1 || Devices.IsDefault || Devices.Length > 256)
            throw new InvalidDataException("不支持的模拟格式或设备数量超过 256。");
        if (Project != null && (view?.Version != Project || Project.Id == Guid.Empty || Project.Revision < 0))
            throw new InvalidDataException("工程身份或修订不一致，请打开原版工程或建立独立配置。");
        HashSet<Guid> ids = [];
        HashSet<string> addresses = [], names = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, (string Dpt, Guid? Reference)> groups = [];
        void Identity(Guid id, string? name)
        {
            if (id == Guid.Empty || !ids.Add(id) || string.IsNullOrWhiteSpace(name) || name.Length > 80
                || name != name.Trim() || name.Any(char.IsControl) || name.EnumerateRunes().Any(r => r.Value == 0xfffd))
                throw new InvalidDataException("虚拟身份重复、缺失或名称不合法。");
        }
        foreach (var d in Devices)
        {
            if (d == null || d.Ports.IsDefault || !Enum.IsDefined(d.Fault) || !Address(d.Address, false)
                || !addresses.Add(d.Address) || !names.Add(d.Name) || d.DelayMs is < 0 or > 600000
                || d.TimeoutMs is < 1 or > 600000 || d.FadeMs is < 0 or > 600000
                || d.PeriodMs is < 0 or > 86400000 or (> 0 and < 100)
                || (d.FadeMs > 0 && !Profiles.IsLight(d.Kind)) || (d.PeriodMs != 0 && !Profiles.IsSensor(d.Kind))
                || (d.Step != 0 && d.PeriodMs == 0))
                throw new InvalidDataException("设备、名称、地址重复或时序非法。周期限传感器，过渡限灯光。");
            Identity(d.Id, d.Name);
            var template = Profiles.Create(d.Kind, d.Name, d.Address);
            if (template.Ports.Length != d.Ports.Length) throw new InvalidDataException("通信对象不完整。");
            HashSet<string> portNames = [];
            foreach (var (p, expected) in d.Ports.Zip(template.Ports))
            {
                if (p == null || p.Channel != expected.Channel || p.Direction != expected.Direction ||
                    p.Number != expected.Number || p.Dpt != expected.Dpt || !portNames.Add(p.Name))
                    throw new InvalidDataException("对象编号、名称、方向、通道或 DPT 与模型不符。");
                Identity(p.Id, p.Name);
                var spec = Profiles.Spec(p.Channel);
                spec.Check(p.Initial);
                if (p.Writable && p.Initial != expected.Initial)
                    throw new InvalidDataException("请在输出对象设置初始值。");
                if (d.Step < spec.Min - spec.Max || d.Step > spec.Max - spec.Min ||
                    (spec.Kind == ValueKind.开关 && d.Step is not (0 or 1 or -1)))
                    throw new InvalidDataException("周期变化步长超出范围。");
                if (p.Group != "" && (!Address(p.Group, true) ||
                    !groups.TryAdd(p.Group, (p.Dpt, p.ProjectGroup)) && groups[p.Group] != (p.Dpt, p.ProjectGroup)))
                    throw new InvalidDataException("组地址无效，或同址对象的 DPT、引用不一致。");
                if (p.ProjectGroup is Guid g && (Project == null || g == Guid.Empty || view == null ||
                    !view.Groups.TryGetValue(g, out var actual) || p.Group == "" ||
                    actual != new GroupReference(g, p.Group, p.Dpt)))
                    throw new InvalidDataException("工程组地址引用、地址或 DPT 已失效。");
            }
            if (Profiles.IsLight(d.Kind) && (d.Output(Channel.电源).Initial == 1) != (d.Output(Channel.亮度).Initial > 0))
                throw new InvalidDataException("灯光初始电源与亮度必须一致。");
        }
    }
}
