using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Events;
using Knx.Projects;
using Knx.Simulation;

namespace Knx.Linkage;

public enum FleetMode { 纯模拟, 实物, 混合 }
public enum Flow { 实物至虚拟, 虚拟至实物, 仅反馈 }
public sealed record Unit(bool Physical, Guid Id, string Name, string Address, string Origin, bool Enabled);

// 原工程对象引用为字符串，虚拟端沿用 M14 GUID。不按显示名称或地址生成新身份。
public sealed record Endpoint(bool Physical, Guid Device, string Object, string Definition,
    Guid? GroupId, string Group, string Dpt, string Address, string Evidence)
{
    [JsonIgnore] public string Label => $"{(Physical ? "工程" : "虚拟")} {Address} · " +
        (Physical ? Object : $"{Definition} {Object[..Math.Min(8,Object.Length)]}") + $" · {Group} · {Dpt}";
}
public sealed record Point(Endpoint Key, Unit Owner, bool Read, bool Write, bool Report, Port? Port)
{
    public string Label => $"{Owner.Name} · {Key.Address} · {Port?.Name ?? Key.Object} · {Key.Group} · {Key.Dpt}";
    public string Capabilities => $"{(Read ? "读 " : "")}{(Write ? "写 " : "")}{(Report ? "反馈" : "")}";
}

public sealed record Route(Guid Id, ProjectVersion Project, Endpoint From, Endpoint To, Flow Flow,
    int DelayMs, bool Enabled)
{
    [JsonIgnore] public string Label => $"{(Enabled ? "" : "停用 ")}{Flow} · {From.Label} → {To.Label} · {DelayMs} ms";
}

public sealed class Catalog
{
    public ProjectView? View { get; }
    public Configuration Virtual { get; }
    public ImmutableArray<Unit> Units { get; }
    public ImmutableDictionary<Endpoint,Point> Points { get; }
    internal readonly Dictionary<Guid,Point> Ports = [];
    internal readonly Dictionary<(string Address,string Group),Point?> Receivers = [];

    public Catalog(CheckedProject? project, Configuration simulation)
    {
        List<Unit> units = [];
        var points = ImmutableDictionary.CreateBuilder<Endpoint,Point>();
        if (project != null)
        {
            var data = project.Data;
            View = new(new(data.Id,data.Revision),data.Nodes.Where(x => x.Kind == Kind.组地址)
                .ToImmutableDictionary(x => x.Id,x => new GroupReference(x.Id,Frame.Group(project.Address(x)),x.Dpt)));
            var actual = data.Nodes.Where(x => x.Kind == Kind.设备).ToDictionary(x => x.Id,
                x => new Unit(true,x.Id,x.Name,Frame.Individual(project.Address(x)),"工程 · " + data.Name,true));
            units.AddRange(actual.Values);
            void Add(Guid device, string reference, string definition, Guid group, string evidence,
                bool read, bool write, bool report)
            {
                var g = View.Groups[group];
                var d = actual[device];
                var key = new Endpoint(true,device,reference,definition,group,g.Address,g.Dpt,d.Address,evidence);
                bool valid = GroupDpt.Bits(g.Dpt) != null && g.Address != "0/0/0";
                var point = new Point(key,d,valid && read,valid && write,valid && report,null);
                points.Add(key,point);
                var source = (d.Address,g.Address);
                if (!Receivers.TryAdd(source,point)) Receivers[source] = null; // 源与组仍有歧义，不能认领
            }
            foreach (var l in data.Links)
                Add(l.Device,l.InstanceId,l.Definition,l.Group,
                    $"{l.Digest}/{l.Catalog}/{l.SourceDevice}/{l.Application}/{l.Version}/{l.Object}",true,true,true);
            foreach (var c in data.Devices)
            {
                var flags = c.Flags.ToDictionary(x => (x.Reference,x.Flag),x => x.Enabled);
                foreach (var a in c.Associations)
                {
                    bool Enabled(string flag) => flags.GetValueOrDefault((a.Reference,flag),true);
                    bool active = !a.Suspended && Enabled("CommunicationFlag");
                    Add(c.Device,a.Reference,a.Definition,a.Group,c.Fingerprint + "/" + c.Digest,
                        active && Enabled("ReadFlag"),active && Enabled("WriteFlag"),active && Enabled("TransmitFlag"));
                }
            }
        }
        simulation.Validate(View);
        Virtual = simulation;
        foreach (var d in simulation.Devices)
        {
            Unit unit = new(false,d.Id,d.Name,d.Address,simulation.Project == null ? "独立模拟" : "工程引用模拟",d.Enabled);
            units.Add(unit);
            foreach (var p in d.Ports)
            {
                var key = new Endpoint(false,d.Id,p.Id.ToString("N"),p.Channel.ToString(),p.ProjectGroup,p.Group,p.Dpt,d.Address,
                    $"{d.Kind}/{p.Number}/{p.Direction}");
                var point = new Point(key,unit,d.Enabled && !p.Writable,d.Enabled && p.Writable,
                    d.Enabled && !p.Writable,p);
                points.Add(key,point);
                Ports.Add(p.Id,point);
            }
        }
        Units = [.. units];
        Points = points.ToImmutable();
    }

    public string Problem(Route route)
    {
        if (route.Id == Guid.Empty || route.Project == null || route.Project != View?.Version)
            return "工程或修订已失效";
        if (route.From == null || route.To == null || !Points.TryGetValue(route.From,out var a) ||
            !Points.TryGetValue(route.To,out var b)) return "设备、对象、来源或组地址已失效";
        if (!a.Report || a.Key.Physical == b.Key.Physical || a.Key.Dpt != b.Key.Dpt ||
            a.Key.Group == "" || b.Key.Group == "" || route.DelayMs is < 0 or > 30000)
            return "映射源、组地址、DPT 或延时无效";
        if (a.Key.Physical && Receivers[(a.Key.Address,a.Key.Group)] == null) return "同源同组存在多个对象";
        return route.Flow switch
        {
            Flow.实物至虚拟 when a.Key.Physical && b.Write => "",
            Flow.虚拟至实物 when b.Key.Physical && b.Write => "",
            Flow.仅反馈 when a.Key.Physical && b.Report => "",
            _ => "方向或能力不符"
        };
    }

    public Route Map(Endpoint from, Endpoint to, Flow flow, int delayMs = 0)
    {
        var route = new Route(Guid.NewGuid(),View?.Version ?? throw new InvalidDataException("需要工程"),
            from,to,flow,delayMs,true);
        if (Problem(route) is { Length: > 0 } issue) throw new InvalidDataException(issue);
        return route;
    }
}
