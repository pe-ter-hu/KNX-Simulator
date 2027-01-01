using System.Text.Json;
using System.Text.Json.Serialization;
using Knx.Desktop;
using Knx.Simulation;

internal static partial class Program
{
    private static async Task CompatibilityReview()
    {
        var root=Directory.CreateTempSubdirectory("m14-compat-");
        try
        {
            var dir=Directory.CreateDirectory(Path.Combine(root.FullName,"VirtualDevices"));
            var path=Path.Combine(dir.FullName,"devices.knxsim");
            var store=new ConfigurationStore(root.FullName);
            var a=Make();
            var b=Make(n:2);
            Test("F03 第一轮格式 1 的 12 种设备、全部通道、方向及六种故障兼容",() =>
            {
                // 第一轮仅用该序列化器生成合法输入，读取只走当前正式入口。
                var old=new JsonSerializerOptions { Converters={ new JsonStringEnumConverter(allowIntegerValues:false) } };
                foreach (var fault in Enum.GetValues<Failure>())
                {
                    var config=Set(Enum.GetValues<DeviceKind>().Select((k,i)=>Make(k,i+1) with {Fault=fault}).ToArray());
                    var bytes=JsonSerializer.SerializeToUtf8Bytes(config,old);
                    File.WriteAllBytes(path,bytes);
                    Check(bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(store.Open(null),old)));
                }
            });
            Test("F01 两个独立存储实例同版竞争仅一方成功，旧主件仍可恢复",() =>
            {
                store.Save(Set(a),null);
                var x=new ConfigurationStore(root.FullName);
                var y=new ConfigurationStore(root.FullName);
                x.Open(null); y.Open(null);
                int wins=0;
                void Attempt(ConfigurationStore writer,Configuration data)
                {
                    try { writer.Save(data,null); Interlocked.Increment(ref wins); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException) { }
                }
                Parallel.Invoke(()=>Attempt(x,Set(a,b)),()=>Attempt(y,Set(b)));
                Check(wins==1 && store.Open(null,true).Devices.Single().Id==a.Id);
                Check(store.Open(null).Devices.Any(d=>d.Id==b.Id));
                Check(!dir.EnumerateFiles("*.tmp").Any());
            });
            File.Move(path,path+".removed");
            var orphan=store.Inspect();
            using var vm=new SimulationViewModel(()=>new(null,()=>true),new(),new(root.FullName));
            vm.NewConfig.Execute(null);
            await FileAction(vm,vm.Save);
            Check(vm.Status.Contains("取消") && orphan==store.Inspect());
            vm.Confirm=_=>true;
            await FileAction(vm,vm.Recover); await FileAction(vm,vm.Save);
            Test("F01 仅余备份时新建拒绝无写入，显式恢复后保留备份",()=>
                Check(store.Open(null).Devices.Single().Id==a.Id && orphan.Backup==store.Inspect().Backup));
        }
        finally { root.Delete(true); }

        foreach (int gap in new[]{100,1000,2000,4000})
        foreach (bool reverse in new[]{false,true})
            Test($"照明复核 2000 ms 过渡、间隔 {gap} ms、先{(reverse ? "色温" : "亮度")}，80% 和 3200 K",()=>
            {
                var d=Make(DeviceKind.RGB) with { FadeMs=2000 };
                using var run=Start(d);
                Write(run,d.Ports[reverse ? 5 : 2],reverse ? 3200 : 80);
                run.Advance(gap);
                Write(run,d.Ports[reverse ? 2 : 5],reverse ? 80 : 3200);
                run.Advance(2000);
                var feedback=Events(run).Where(e=>e.Kind==Knx.Events.EventKind.模拟反馈).ToArray();
                Check(State(run,d,Channel.亮度)==80 && State(run,d,Channel.色温)==3200 && run.Scheduled==0);
                Check(feedback.Single(e=>e.ObjectId==d.Ports[3].Id).Value?.Number==80 &&
                    feedback.Single(e=>e.ObjectId==d.Ports[6].Id).Value?.Number==3200);
            });
    }
}
