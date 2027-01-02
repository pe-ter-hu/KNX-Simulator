using System;
using System.Linq;
using Knx.Linkage;
using Knx.Projects;
using Knx.Simulation;

internal sealed class Inputs
{
    public readonly CheckedProject Project;
    public readonly Catalog Catalog;
    public readonly Knx.Simulation.Device Lamp, Sensor;
    public readonly Endpoint A,B,Level,Byte,Power,Feedback,Dim,Light,Motion;
    public Endpoint Key(Port port) => Catalog.Points.Values.Single(x => x.Port == port).Key;
    public Endpoint Input(Channel ch) => Key(Lamp.Ports.Single(p => p.Writable && p.Channel == ch));
    public Endpoint Output(Channel ch) => Key(Lamp.Output(ch));

    public Inputs(int fade = 0, int delay = 0, int period = 0, bool ambiguous = false)
    {
        Node NodeOf(Kind kind, int n = 1, Node? parent = null, string dpt = "") =>
            new(Guid.NewGuid(),kind,kind.ToString(),parent?.Id ?? default,n,Dpt:dpt);
        var area = NodeOf(Kind.区域);
        var line = NodeOf(Kind.线路,1,area);
        var a = NodeOf(Kind.设备,1,line);
        var b = NodeOf(Kind.设备,2,line);
        var high = NodeOf(Kind.主组);
        var middle = NodeOf(Kind.中组,1,high);
        var g = NodeOf(Kind.组地址,1,middle,"1.001");
        var l = NodeOf(Kind.组地址,2,middle,"5.001");
        var v = NodeOf(Kind.组地址,3,middle,"5.010");
        GroupAssociation Edge(Node group,string id) => new(id,id,group.Id,group.Dpt,
            group == g ? 1 : 8,1,"未核实","手工",false);
        DeviceConfiguration DeviceOf(Node d,params GroupAssociation[] links) => new(d.Id,
            new("M","H","1","P","K","APP",1),new string('A',64),new string('B',64),[],[],[.. links]);
        var first = DeviceOf(a,Edge(g,"开关"),Edge(l,"亮度"),Edge(v,"档位"));
        if (ambiguous) first = first with { Associations = first.Associations.Add(Edge(g,"另一个对象")) };
        var engineering = new Engineering(Guid.NewGuid(),1,"隔离照明演练","",[area,line,a,b,high,middle,g,l,v],[])
            { Configurations = new([first,DeviceOf(b,Edge(g,"开关"))]) };
        Project = new(engineering);
        var lamp = Profiles.Create(DeviceKind.RGB,"灯具 B","2.1.1");
        Lamp = lamp with { FadeMs = fade, DelayMs = delay,
            Ports = [.. lamp.Ports.Select(p => p with { Group = $"2/1/{p.Number+1}" })] };
        var sensor = Profiles.Create(DeviceKind.移动,"传感器 C","2.1.2");
        Sensor = sensor with { PeriodMs = period, Step = period == 0 ? 0 : 1,
            Ports = [sensor.Ports[0] with { Group = Lamp.Ports[0].Group }] };
        Catalog = new(Project,Configuration.Empty.Add(Lamp).Add(Sensor));
        Endpoint Real(Node d,string name) => Catalog.Points.Keys.Single(p => p.Device == d.Id && p.Object == name);
        A = Real(a,"开关"); B = Real(b,"开关"); Level = Real(a,"亮度"); Byte = Real(a,"档位");
        Power = Input(Channel.电源); Feedback = Output(Channel.电源);
        Dim = Input(Channel.亮度); Light = Output(Channel.亮度); Motion = Key(Sensor.Ports[0]);
    }
}
