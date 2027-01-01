using System.Globalization;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static Device Lamp(DeviceKind kind = DeviceKind.RGB, int level = 0, int fade = 2000, int delay = 0)
    {
        var d = Make(kind) with { FadeMs = fade, DelayMs = delay, TimeoutMs = 10000 };
        return d with { Ports = [.. d.Ports.Select(p => p.Writable ? p : p.Channel switch
        {
            Channel.亮度 => p with { Initial = level },
            Channel.电源 => p with { Initial = level > 0 ? 1 : 0 },
            _ => p
        })] };
    }

    private static Device Motion(int period, int initial = 0, int index = 2, int delay = 0)
    {
        var d = Bind(Make(DeviceKind.移动, index), 0, "1/1/1") with { PeriodMs = period, DelayMs = delay };
        return d with { Ports = [d.Ports[0] with { Initial = initial }] };
    }

    // 每个脚本使用自己的运行和群组接收端。在线工作区只接内存 Probe，模拟器不取得发送入口。
    private sealed class LightTrial : IDisposable
    {
        private readonly Probe _probe;
        private readonly OnlineWorkspace _online;
        private readonly Device[] _sensors;
        private readonly List<string> _actions = [], _samples = [];
        private int _maxJobs, _maxUnread;
        public readonly Device Light;
        public readonly Simulator Run;
        public readonly GroupEvents Page;
        public readonly List<BusinessEvent> Rows = [];
        public decimal Level => State(Run, Light, Channel.亮度);
        public decimal Power => State(Run, Light, Channel.电源);
        public decimal Kelvin => State(Run, Light, Channel.色温);
        public decimal Color => State(Run, Light, Channel.RGB);

        public LightTrial(Probe probe, OnlineWorkspace online, Device d, params Device[] linked)
        {
            _probe = probe;
            _online = online;
            Light = d;
            _sensors = [.. linked.Where(x => Profiles.IsSensor(x.Kind))];
            Run = Start([d, ..linked]);
            Page = new MonitorViewModel(online, MonitorKind.Group).Events!;
            Page.Frozen = true;
            Page.Attach(Run.EventStream, null);
            Drain();
        }

        public void Drain()
        {
            _maxJobs = Math.Max(_maxJobs, Run.Scheduled);
            _maxUnread = Math.Max(_maxUnread, Run.Pending);
            if (Run.Pending == 0) return;
            var events = Events(Run);
            Page.Append(events);
            Check(Page.Rejected == 0 && events.All(e => e.Source == EventSource.虚拟设备 &&
                e.Capture == null && e.Id.Run == Run.Run && e.Correlation != Guid.Empty));
            Rows.AddRange(events);
        }

        public void Step(int ms) { Run.Advance(ms); Drain(); }
        public void Note(string action) => _actions.Add($"{Run.ElapsedMs}:{action}");

        public void Send(int port, decimal value, bool group = false, Guid? id = null, bool accepted = true)
        {
            var p = Light.Ports[port];
            string display = p.Channel == Channel.RGB ? $"#{(int)value:X6}" : Number(value);
            Note($"{(group ? "组" : "")}{p.Channel}={display}{(accepted ? "" : "(同ID)")}");
            var data = Value(p,value);
            Check((group ? Run.WriteGroup(p.Group,p.Dpt,data,id) : Run.Submit(p.Id,p.Dpt,data,id)) == accepted);
            Drain();
        }

        public void Signal(int index, int value)
        {
            Note($"移动{index + 1}={value}");
            Write(Run,_sensors[index].Ports[0],value);
            Drain();
        }

        private static string Number(decimal value) => value.ToString("0.####",CultureInfo.InvariantCulture);
        public void Sample()
        {
            string value = $"{Number(Level)}/{Power}";
            if (Light.Kind is DeviceKind.色温 or DeviceKind.RGB) value += $"/{Kelvin}";
            if (Light.Kind == DeviceKind.RGB) value += $"/#{(int)Color:X6}";
            _samples.Add($"{Run.ElapsedMs}={value}");
        }

        public BusinessEvent[] Feedback(Channel channel) =>
            Rows.Where(e => e.ChannelMatches(Light.Output(channel))).ToArray();

        public bool Completed(Channel channel, decimal value, long at, Guid correlation) =>
            Feedback(channel).Count(e => e.Quality == Quality.正常 && e.ElapsedMs == at &&
                e.Correlation == correlation && e.Value?.Number == value) == 1;

        // 先保存正式观测，再隔离周期源并另做开灯读数。附加探针不改变原脚本计数。
        public void Record(string name, string target, bool match, decimal? restore = null, bool compare = false)
        {
            Sample();
            string sensors = _sensors.Length == 0 ? "—" : string.Join("+",_sensors.Select(d =>
                $"{d.Ports[0].Initial}/{d.DelayMs}/{d.PeriodMs}"));
            string quality = string.Join(",",Rows.GroupBy(e => e.Quality).OrderBy(g => g.Key).Select(g => $"{g.Key}{g.Count()}"));
            int chains = Rows.Select(e => e.Correlation).Distinct().Count();
            var counters = $"{Run.Cancelled}|{Run.Scheduled}/{_maxJobs}/{_maxUnread}|{Run.Loops}|{Rows.Count}/{chains}|{quality}";
            Check(Run.Lost == 0 && Run.Pending == 0 && Rows.Count > 0 && Run.Loops == 0 &&
                Rows.All(e => e.Cause == null || e.Cause.Value.Sequence < e.Id.Sequence));
            string memory = "—";
            if (restore != null)
            {
                foreach (var sensor in _sensors) Run.SetFault(sensor.Id,Failure.离线);
                Run.Advance(Light.DelayMs + Light.FadeMs);
                if (Level > 0)
                {
                    Write(Run,Light.Ports[0],0);
                    Run.Advance(Light.DelayMs + Light.FadeMs);
                }
                Write(Run,Light.Ports[0],1);
                Run.Advance(Light.DelayMs + Light.FadeMs);
                Drain();
                memory = Number(Level);
                match &= Level == restore && Power == 1;
            }
            Check(_probe.Sends == 0 && _online.Tx == 0 && _online.Bus.Count == 0 && _online.Group.Count == 0);
            string input = $"{Light.Kind}|{Light.Output(Channel.亮度).Initial}|{Light.FadeMs}/{Light.DelayMs}|{sensors}";
            Console.WriteLine($"灯光复核|{name}|{input}|{string.Join(",",_actions)}|{target}|{string.Join(",",_samples)}|{memory}|{counters}|虚拟设备|{_probe.Sends}/{_online.Tx}|{(match ? "符合" : "偏离")}");
            if (!compare) Test("F06 " + name, () => Check(match));
        }

        public void Dispose()
        {
            Page.Detach(Run.Run);
            Run.Dispose();
            Check(Run.Pending == 0 && Run.Scheduled == 0);
        }
    }

    private static async Task LightReview(bool compare)
    {
        var port = new Probe();
        await using var online = new OnlineWorkspace(port,new(Transport.Usb,"memory"));
        online.Connect();
        await port.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        foreach (bool on in new[] {true,false})
        foreach (var kind in new[] { DeviceKind.调光, DeviceKind.色温, DeviceKind.RGB })
        foreach (int period in new[] {0,100,500,1000,1999,2000,2001,2500})
        {
            var light = Bind(Lamp(kind,on ? 0 : 80),0,"1/1/1");
            var sensor = Motion(period,on ? 0 : 1);
            using var t = new LightTrial(port,online,light,sensor);
            int power = on ? 1 : 0, end = on ? 100 : 0;
            t.Signal(0,power);
            var original = t.Rows[0].Correlation;
            decimal mid = -1, due = -1;
            for (int i=1;i<=60;i++)
            {
                t.Step(1000);
                if (i == 1) { mid = t.Level; t.Sample(); }
                if (i == 2) { due = t.Level; t.Sample(); }
            }
            int repeats = period == 0 ? 0 : 60000 / period;
            var requests = t.Rows.Where(e => e.Kind == EventKind.控制请求).ToArray();
            bool match = mid == (on ? 50 : 40) && due == end && t.Level == end && t.Power == power &&
                t.Run.Mode == RunState.运行 && t.Run.Cancelled == 0 && t.Run.Scheduled == (period == 0 ? 0 : 1) &&
                t.Completed(Channel.亮度,end,2000,original) && t.Completed(Channel.电源,power,2000,original) &&
                requests.Length == repeats + 1 && requests.Select(e => e.Correlation).Distinct().Count() == repeats+1 &&
                t.Rows.Count(e => e.Kind == EventKind.周期上报) == repeats &&
                t.Rows.Count(e => e.Quality == Quality.重复 && e.Kind == EventKind.处理结果) == repeats &&
                t.Feedback(Channel.亮度).Length == repeats+1 && t.Feedback(Channel.电源).Length == repeats+1 &&
                t.Feedback(Channel.亮度).Last().Value?.Number == end && t.Feedback(Channel.电源).Last().Value?.Number == power;
            t.Record($"{(on ? "A" : "B")}-{kind}-{period}",$"{end}@2000",match,on ? 100 : 80,compare);
        }
        foreach (var kind in new[] {DeviceKind.调光,DeviceKind.色温,DeviceKind.RGB})
        {
            using var t = new LightTrial(port,online,Lamp(kind));
            t.Send(2,80); t.Step(2000); t.Sample();
            t.Send(0,0); t.Step(1000); t.Sample();
            bool mid = t.Level == 40;
            t.Send(0,0); t.Step(1000); t.Sample();
            bool due = t.Level == 0 && t.Power == 0;
            t.Step(1000); t.Sample();
            t.Send(0,1); t.Step(2000);
            t.Record($"C-{kind}","80@2000,0@4000,80@7000",mid && due && t.Level == 80 && t.Power == 1 &&
                t.Run.Cancelled == 0 && t.Run.Scheduled == 0 && t.Feedback(Channel.亮度).Last().Value?.Number == 80,80,compare);
        }
        foreach (var (index,value) in new[]{(2,80),(5,3200),(7,0xff0000)})
        {
            using var t = new LightTrial(port,online,Lamp());
            var channel = t.Light.Ports[index].Channel;
            t.Send(index,value); t.Step(1000); t.Sample(); t.Send(index,value);
            t.Step(1000); t.Sample();
            bool due = State(t.Run,t.Light,channel) == value;
            t.Step(1000);
            t.Record($"D-{channel}",(index == 7 ? "#FF0000" : value.ToString())+"@2000",due &&
                State(t.Run,t.Light,channel) == value && t.Run.Cancelled == 0 && t.Run.Scheduled == 0 &&
                t.Completed(channel,value,2000,t.Rows[0].Correlation) &&
                t.Rows.Count(e => e.Kind == EventKind.处理结果 && e.Quality == Quality.重复) == 1,
                index == 2 ? 80 : null,compare);
        }
        if (!compare) LightBoundaries(port,online);
    }
}
