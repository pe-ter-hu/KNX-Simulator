using System.Collections.Immutable;

namespace Knx.Projects;

// v3 只保存用户选择和来源证据。动态结果按同版原包重新求值，不保存为设备反馈。
public sealed record ParameterOverride(string Reference, string Definition, string Raw);
public sealed record FlagOverride(string Reference, string Definition, string Flag, bool Enabled);
public sealed record GroupAssociation(string Reference, string Definition, Guid Group, string Type, int Bits,
    int Order, string Role, string Source, bool Suspended);
public sealed record DeviceConfiguration(Guid Device, ProductKey Key, string Fingerprint, string Digest,
    ImmutableArray<ParameterOverride> Parameters, ImmutableArray<FlagOverride> Flags,
    ImmutableArray<GroupAssociation> Associations)
{
    public string Describe()
    {
        var lines = new List<string> { $"{Device} · {Key} · {Fingerprint} · 原包 {Digest}" };
        lines.AddRange(Parameters.Select(p=>$"参数 {p.Definition} / {p.Reference} = {p.Raw}"));
        lines.AddRange(Flags.Select(f=>$"标志 {f.Definition} / {f.Reference} {f.Flag} = {f.Enabled}"));
        lines.AddRange(Associations.Select(a=>$"关联 {a.Reference} → {a.Group} · {a.Type} / {a.Bits} bit · {a.Order} · {a.Role} · {a.Source} {(a.Suspended?"已停用":"需核实")}"));
        return string.Join("\n",lines);
    }
}

public sealed record DeviceConfigurations(ImmutableArray<DeviceConfiguration> Items)
{
    internal void Validate(CheckedProject project)
    {
        if (Items.IsDefault || Items.Length > 100000) throw new InvalidDataException("配置集合异常。");
        static bool Hash(string? value) => value is {Length:64} && value.All(char.IsAsciiHexDigit);
        static void Id(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length>512 || value.Trim()!=value ||
                value.Any(char.IsControl) || value.EnumerateRunes().Any(r=>r.Value==0xfffd))
                throw new InvalidDataException("实例字段为空、过长或字符非法。");
        }
        var devices = new HashSet<Guid>();
        var imported = project.Data.Links.Select(x=>x.Device).ToHashSet();
        int budget = 200000;
        foreach (var c in Items)
        {
            if (c == null || !devices.Add(c.Device) || project.Get(c.Device).Kind!=Kind.设备 ||
                imported.Contains(c.Device) || !Hash(c.Digest) || !Hash(c.Fingerprint) || c.Key is not {} k ||
                c.Parameters.IsDefault || c.Flags.IsDefault || c.Associations.IsDefault ||
                c.Associations.Length>10000 || (budget-=c.Parameters.Length+c.Flags.Length+c.Associations.Length)<0)
                throw new InvalidDataException("设备配置重复、来源冲突、证据错误或集合超限。");
            foreach (var key in new[]{k.Maker,k.Hardware,k.HardwareVersion,k.Product,k.Assignment,k.Application}) Id(key);
            var parameters = new HashSet<string>();
            foreach (var p in c.Parameters)
            {
                if (p==null || !parameters.Add(p.Reference)) throw new InvalidDataException("实例参数缺失或重复。");
                Id(p.Reference); Id(p.Definition);
                if (p.Raw==null || p.Raw.Length>512 || p.Raw.Any(ch=>ch<' ' || ch>'~'))
                    throw new InvalidDataException("实例原值为空引用、过长或字符非法。");
            }
            var refs = new Dictionary<string,string>();
            void ObjectRef(string reference,string definition)
            {
                Id(reference); Id(definition);
                if (!refs.TryAdd(reference,definition) && refs[reference]!=definition)
                    throw new InvalidDataException("通信对象引用不一致。");
            }
            var flags = new HashSet<(string,string)>();
            foreach (var f in c.Flags)
            {
                if (f==null || !flags.Add((f.Reference,f.Flag)) || f.Flag is not
                    ("CommunicationFlag" or "ReadFlag" or "WriteFlag" or "TransmitFlag" or "UpdateFlag" or "ReadOnInitFlag"))
                    throw new InvalidDataException("通信标志重复或未知。");
                ObjectRef(f.Reference,f.Definition);
            }
            var edges = new HashSet<(string,Guid)>();
            var order = new Dictionary<string,int>();
            foreach (var a in c.Associations)
            {
                if (a==null || a.Source!="手工" || a.Role!="未核实" || !edges.Add((a.Reference,a.Group)) ||
                    a.Order!=order.GetValueOrDefault(a.Reference)+1 || project.Get(a.Group) is not {Kind:Kind.组地址} node ||
                    node.Dpt!=a.Type || a.Bits<=0 || a.Bits!=(a.Type switch {"1.001"=>1,"5.001" or "5.010"=>8,_=>0}))
                    throw new InvalidDataException("手工关联重复、失配或顺序、类型、来源错误。");
                ObjectRef(a.Reference,a.Definition);
                order[a.Reference]=a.Order;
            }
        }
    }
}
