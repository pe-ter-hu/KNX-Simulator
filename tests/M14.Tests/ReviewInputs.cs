using Knx.Desktop;
using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    // 相同输入可以单独运行，记录旧版观察结果时不以新版预期中断其余对照。
    private static async Task ReviewInputs(bool compareOnly)
    {
        void Compare(string id, string actual, string expected)
        {
            Console.WriteLine($"复核|{id}|{actual}|{(actual == expected ? "符合" : "偏离")}");
            if (!compareOnly) Test($"{id} 原始输入 · {expected}", () => Check(actual == expected));
        }
        var root = Directory.CreateTempSubdirectory("m14-review-");
        try
        {
            var store = new ConfigurationStore(root.FullName);
            SimulationViewModel Window() => new(() => new(null, () => true), new(), new(root.FullName));
            using var first = Window();
            for (int i = 0; i < 2; i++)
            {
                first.Add.Execute(null);
                first.Save.Execute(null);
                await first.Pending;
            }
            string Counts() => $"{store.Open(null).Devices.Length}/{store.Open(null,true).Devices.Length}";
            Check(Counts() == "2/1");
            using var cold = Window();
            int prompts = 0;
            cold.Confirm = _ => { prompts++; return false; };
            for (int i = 1; i <= 2; i++)
            {
                cold.Save.Execute(null);
                await cold.Pending;
                Compare($"F01-{i}", $"主/备 {Counts()} 确认 {prompts}", "主/备 2/1 确认 0");
            }
            // F01 在旧树上已清空两份文件，故 F03 单独创建相同的有效输入。
            var other = new ConfigurationStore(Path.Combine(root.FullName, "enum"));
            other.Save(Set(Make()),null);
            string path = Path.Combine(root.FullName,"enum","VirtualDevices","devices.knxsim");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            json["Devices"]![0]!["Fault"] = "无响应, 超时";
            File.WriteAllText(path, json.ToJsonString());
            string result;
            try { result = other.Open(null).Devices.Single().Fault.ToString(); }
            catch (System.Text.Json.JsonException) { result = "拒绝"; }
            Compare("F03-1",result,"拒绝");
        }
        finally { root.Delete(true); }

        foreach (int delay in new[] { 0,150,250 })
        {
            var sensor = Make(DeviceKind.温度) with { PeriodMs = 100, DelayMs = delay, Step = 1 };
            using var s = Start(sensor);
            s.Advance(600 + delay);
            Compare($"F02-{delay}",string.Join(",",Events(s).Where(e => e.Kind == EventKind.模拟反馈)
                .Select(e => e.Value!.Value.Number)), "21,22,23,24,25,26");
        }
        foreach (var kind in new[] { DeviceKind.温度,DeviceKind.移动 })
        {
            bool motion = kind == DeviceKind.移动;
            var d = Bind(Make(kind),0,"1/1/1") with { PeriodMs = 100, DelayMs = 150 };
            var actuator = Bind(Make(n:2),0,"1/1/1");
            using var s = motion ? Start(d,actuator) : Start(d);
            s.Advance(50);
            Write(s,d.Ports[0],motion ? 1 : 25);
            s.Advance(800);
            var rows = Events(s).Where(e => e.Kind == EventKind.模拟反馈 && e.DeviceId == (motion ? actuator.Id : d.Id));
            Compare($"F02-{kind}",string.Join(",",rows.Select(e => $"{e.ElapsedMs}={e.Value!.Value.Number}")),
                string.Join(",",new[] {200,250,350,450,550,650,750,850}.Select(t => $"{t}={(motion ? 1 : 25)}")));
        }
        var device = Make();
        using (var s = Start(device))
        {
            Write(s,device.Ports[0],1);
            var rows = Events(s);
            var page = new GroupEvents();
            void Attach() => page.Attach(s.EventStream,null);
            Attach();
            page.Append([rows[0], rows[1] with { Correlation = Guid.NewGuid() },
                rows[1] with { Id = new(s.Run,8), Cause = new(s.Run,7) }]);
            Compare("F04-1",$"留存 {page.Count} 拒绝 {page.Rejected}", "留存 1 拒绝 2");
            page.Detach(s.Run);
            int count = page.Count;
            try { Attach(); page.Append([rows[0]]); } catch (InvalidOperationException) { }
            Compare("F04-2",$"旧运行新增 {page.Count - count}","旧运行新增 0");
        }
        foreach (string action in new[] { "离线","释放","溢出" })
        {
            var d = Make(DeviceKind.RGB) with { FadeMs = 2000 };
            using var s = new Simulator(Set(d),capacity:action == "溢出" ? 3 : 4096);
            Write(s,d.Ports[2],80);
            s.Advance(1000);
            Check(State(s,d,Channel.亮度)==40);
            if (action=="离线") s.SetFault(d.Id,Failure.离线);
            else if (action=="释放") s.Dispose();
            else Reject(() => Write(s,d.Ports[5],3000));
            Compare($"F05-{action}",State(s,d,Channel.亮度).ToString("0"),"40");
        }
    }
}
