using System.Diagnostics;
using System.Text.Json;
using Knx.Application;
using Knx.Offline;
using Knx.Projects;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static void SimulateExit(string folder)
    {
        using var partial = File.Create(Path.Combine(folder,"VirtualDevices","devices.knxsim.aborted.tmp"));
        partial.Write("{\"Version\":"u8);
        partial.Flush(true);
        Environment.Exit(54);
    }

    private static void ConfigurationCases()
    {
        var d = Bind(Make(),0,"1/1/1");
        Test("编辑保留身份、复制重建身份并解除绑定、删除失效", () =>
        {
            var copy = d.Copy("副本","1.1.2");
            var config = Set(d).Add(copy).Replace(d with { Name = "新名称", Address = "1.2.1", Enabled = false });
            config.Validate(null);
            Check(!config.Find(d.Id).Enabled && config.Find(d.Id).Ports[0].Id == d.Ports[0].Id);
            Check(copy.Id != d.Id && copy.Ports.All(p => p.Group == "" && p.Id != d.Ports[p.Number].Id));
            Reject(() => config.Remove(d.Id).Find(d.Id));
            Reject(() => config.Replace(d with { Ports = copy.Ports }));
        });
        foreach (var addr in new[] { "16.1.1", "1.16.1", "1.1.0", "01.1.1", "1.1.256" })
            Test($"非法物理地址 {addr}", () => Reject(() => Set(d with { Address = addr }).Validate(null)));
        foreach (var addr in new[] { "0/0/0", "1/1/01", "1/8/0", "32/0/0", "1/1/256" })
            Test($"非法组地址 {addr}", () => Reject(() => Set(Bind(d,0,addr)).Validate(null)));
        Test("名称、身份、地址和组 DPT 冲突", () =>
        {
            var b = Make(DeviceKind.调光,2);
            foreach (var bad in new[] { b with { Name = d.Name }, b with { Address = d.Address }, b with { Id = d.Id },
                Bind(b,2,"1/1/1"), b with { Name = " " }, b with { Fault = (Failure)88 } })
                Reject(() => Set(d,bad).Validate(null));
        });
        Test("对象身份、方向、名称、DPT 及缺失对象", () =>
        {
            var p = d.Ports[0];
            foreach (var bad in new[] { p with { Id = d.Id }, p with { Number = 1 }, p with { Dpt = "1.018" },
                p with { Direction = Direction.输出 }, p with { Name = d.Ports[1].Name }, p with { Initial = 1 } })
                Reject(() => Set(d with { Ports = [bad,d.Ports[1]] }).Validate(null));
            Reject(() => Set(d with { Ports = [] }).Validate(null));
        });
        Test("周期、超时、步长与过渡参数边界", () =>
        {
            var s = Make(DeviceKind.存在);
            foreach (var bad in new[] { d with { DelayMs = -1 }, d with { TimeoutMs = 0 }, d with { FadeMs = 5 },
                s with { PeriodMs = 99 }, s with { Step = 1 }, s with { PeriodMs = 100, Step = 0.5m } })
                Reject(() => Set(bad).Validate(null));
        });
        var root = Directory.CreateTempSubdirectory("virtual-");
        try
        {
            var store = new ConfigurationStore(root.FullName);
            var path = Path.Combine(root.FullName,"VirtualDevices","devices.knxsim");
            Test("全部模板、配置和身份重开，备份可恢复", () =>
            {
                var devices = Enum.GetValues<DeviceKind>().Select((k,i) => Make(k,i+1)).ToArray();
                var config = Set(devices);
                store.Save(config,null);
                Check(JsonSerializer.Serialize(config) == JsonSerializer.Serialize(store.Open(null)));
                store.Save(Set(d),null);
                Check(store.Open(null).Devices[0].Id == d.Id && store.Open(null,true).Devices.Count() == devices.Length);
            });
            Test("损坏、重复属性、重复身份、未来版本、未知字段和缺项拒绝", () =>
            {
                string json = File.ReadAllText(path);
                var old = store.Open(null);
                foreach (string bad in new[] { "", "{", "null", json.Replace("\"Version\":1", "\"Version\":2"),
                    json.Replace("\"Version\":1", "\"Version\":1,\"Version\":1"), json.Replace("\"Enabled\":true,", ""),
                    json.Replace("\"Version\":1", "\"Version\":1,\"Verified\":true"),
                    json.Replace(d.Ports[1].Id.ToString(), d.Ports[0].Id.ToString()) })
                {
                    File.WriteAllText(path,bad);
                    Reject(() => store.Open(null));
                    Check(old.Devices.Single().Id == d.Id);
                }
                var bak = File.ReadAllBytes(path+".bak");
                Reject(()=>store.Save(old,null));
                store.Save(old,null,store.Inspect());
                Check(bak.SequenceEqual(File.ReadAllBytes(path+".bak")));
            });
            Test("保存失败、异常进程退出后保留完整原件", () =>
            {
                var old = File.ReadAllBytes(path);
                using (File.Open(path+".lock",FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    Reject(() => store.Save(Configuration.Empty,null));
                var child = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                if (Path.GetFileNameWithoutExtension(child.FileName) == "dotnet") child.ArgumentList.Add(typeof(Program).Assembly.Location);
                child.ArgumentList.Add("--crash"); child.ArgumentList.Add(root.FullName);
                using var process = Process.Start(child)!;
                Check(process.WaitForExit(15000) && process.ExitCode == 54);
                Check(File.Exists(path+".aborted.tmp") && old.SequenceEqual(File.ReadAllBytes(path)) && store.Open(null).Devices.Single().Id == d.Id);
            });
            Test("工程只读投影、同地址新身份、重开与修订隔离", () =>
            {
                var workspace = new OfflineWorkspace(new SampleSource());
                var shell = new ShellViewModel(workspace,_ => true);
                var editor = workspace.Projects.Editor;
                var independent = shell.ReadContext();
                editor.Create("照明");
                Guid Add(Kind kind, Guid parent = default, string dpt = "")
                {
                    var n = new Node(Guid.NewGuid(),kind,kind.ToString(),parent,1,Dpt:dpt);
                    editor.Apply(editor.Add(n),true);
                    return n.Id;
                }
                Guid group = Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),"1.001");
                string file = Path.Combine(root.FullName,"test.knxwork");
                editor.Save(file);
                byte[] original = File.ReadAllBytes(file);
                var context = shell.ReadContext();
                var view = context.Project!;
                var config = Set(Bind(d,0,"1/1/1",group)) with { Project = view.Version };
                Check(!independent.IsCurrent() && context.IsCurrent());
                store.Save(config,view);
                using var run = new Simulator(store.Open(view),view);
                Write(run,d.Ports[0],1);
                Check(Events(run).All(x => x.Project == view.Version));
                Reject(() => store.Open(null));
                Reject(() => store.Open(view with { Groups = view.Groups.Remove(group) }));
                Reject(() => store.Open(view with { Groups = view.Groups.SetItem(group, new(Guid.NewGuid(),"1/1/1","1.001")) }));
                Reject(() => store.Open(view with { Groups = view.Groups.SetItem(group, new(group,"1/1/1","1.018")) }));
                Reject(() => store.Open(view with { Version = view.Version with { Id = Guid.NewGuid() } }));
                Check(File.ReadAllBytes(file).SequenceEqual(original) && !editor.Dirty);
                editor.Open(file);
                Check(!context.IsCurrent());
                var reloaded = shell.ReadContext();
                store.Open(reloaded.Project);
                editor.Apply(editor.Info("新修订",""),true);
                Check(!reloaded.IsCurrent());
                Reject(() => store.Open(shell.ReadContext().Project));
                shell.Close();
            });
            Test("编程替身目录与未决原件保护", () =>
            {
                var folder = Directory.CreateDirectory(Path.Combine(root.FullName,"Programming-Sim"));
                var pending = Path.Combine(folder.FullName,"fixture.pending");
                File.WriteAllText(pending,"待人工核实");
                var stamp = File.GetLastWriteTimeUtc(pending);
                Reject(() => new ConfigurationStore(folder.FullName).Save(Set(d),null));
                store.Save(Set(d),null);
                using var s = Start(d);
                Write(s,d.Ports[0],1); Read(s,d.Ports[1]);
                Check(folder.EnumerateFiles().Count() == 1 && File.ReadAllText(pending) == "待人工核实" &&
                    stamp == File.GetLastWriteTimeUtc(pending));
            });
        }
        finally { root.Delete(true); }
    }
}
