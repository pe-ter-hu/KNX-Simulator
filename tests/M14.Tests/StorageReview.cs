using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Knx.Desktop;
using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task FileAction(SimulationViewModel model, ActionCommand command)
    {
        command.Execute(null);
        await model.Pending.WaitAsync(TimeSpan.FromSeconds(10));
        Check(!model.Busy);
    }

    private static async Task StorageReview()
    {
        var root = Directory.CreateTempSubdirectory("m14-versions-");
        try
        {
            var folder = Path.Combine(root.FullName,"VirtualDevices");
            var path = Path.Combine(folder,"devices.knxsim");
            var backup = path + ".bak";
            var store = new ConfigurationStore(root.FullName);
            SimulationViewModel Create() => new(() => new(null, () => true),new(),new(root.FullName));
            static (string Bytes, DateTime Time) Image(string file) =>
                (Convert.ToBase64String(File.ReadAllBytes(file)), File.GetLastWriteTimeUtc(file));
            var a = Make();
            var b = Make(n:2);
            var one = store.Save(Set(a),null,default);
            var two = store.Save(Set(a,b),null,one);
            var originals = (Image(path),Image(backup));
            Test("F01 无读取版本拒写，重复保存不轮换主备", () =>
            {
                Reject(()=>new ConfigurationStore(root.FullName).Save(Configuration.Empty,null));
                Reject(()=>store.Save(Set(a),null,one));
                Check(store.Save(Set(a,b),null,two)==two);
                Check(originals==(Image(path),Image(backup)));
            });
            using var model = Create();
            Check(model.FileState==ConfigurationState.未加载 && !model.CanSave);
            await FileAction(model,model.Save);
            model.NewConfig.Execute(null);
            Check(model.FileState==ConfigurationState.新建 && model.CanSave);
            int prompts=0;
            model.Confirm = _ => { prompts++; return false; };
            await FileAction(model,model.Save);
            model.Add.Execute(null);
            var candidate = model.Selected!;
            await FileAction(model,model.Save);
            Test("F01 未加载、明确新建空和非空，拒绝后内存、主备内容和时间不变", () =>
            {
                Check(prompts==2 && model.Selected==candidate && model.CanSave);
                Check(originals==(Image(path),Image(backup)) && !Directory.EnumerateFiles(folder,"*.old").Any());
            });
            model.Confirm = _ => true;
            await FileAction(model,model.Save);
            var saved = (Image(path),Image(backup));
            await FileAction(model,model.Save);
            Test("F01 明确替换未读取主件时原件另存，重复保存无写入", () =>
            {
                Check(!model.CanSave && model.FileState==ConfigurationState.已保存 && store.Open(null).Devices.Single().Id==candidate.Id);
                Check(saved==(Image(path),Image(backup)) && saved.Item2==originals.Item2);
                Check(Image(Directory.GetFiles(folder,"*.old").Single()).Bytes==originals.Item1.Bytes);
            });
            model.Delete.Execute(null);
            Check(model.FileState==ConfigurationState.主动清空);
            model.Confirm = _ => false;
            await FileAction(model,model.Save);
            Check(saved==(Image(path),Image(backup)) && model.Devices.Count==0 && model.CanSave);
            model.Confirm = prompt => prompt.Contains("空配置");
            await FileAction(model,model.Save);
            Test("F01 主动清空拒绝及同意，空文件重开，备份仍可读", () =>
            {
                Check(store.Open(null).Devices.Length==0 && store.Open(null,true).Devices.Single().Id==candidate.Id);
            });
            await FileAction(model,model.Recover);
            Check(model.FileState==ConfigurationState.备份恢复 && model.Selected!.Id==candidate.Id);
            var recovered = (Image(path),Image(backup));
            await FileAction(model,model.Save);
            Check(recovered==(Image(path),Image(backup)) && model.CanSave);
            model.Confirm = _ => true;
            await FileAction(model,model.Save);
            Test("F01 备份恢复单独确认，拒绝和同意均不消耗恢复源", () =>
                Check(store.Open(null).Devices.Single().Id==candidate.Id && recovered.Item2==Image(backup)));

            using var peer = Create();
            await FileAction(peer,peer.Open);
            await FileAction(model,model.Open);
            Check(model.FileState==ConfigurationState.已加载);
            model.Add.Execute(null);
            Check(model.FileState==ConfigurationState.已修改);
            await FileAction(model,model.Save);
            var latest = (Image(path),Image(backup));
            peer.Add.Execute(null);
            peer.Confirm = _ => true;
            await FileAction(peer,peer.Save);
            Test("F01 两个窗口先读后写，过期一方拒绝覆盖且保留草稿", () =>
                Check(peer.Status.Contains("已变化") && peer.CanSave && latest==(Image(path),Image(backup))));
            using var concurrent = Create();
            concurrent.Add.Execute(null);
            concurrent.Confirm = _ =>
            {
                store.Save(Set(b),null,store.Inspect());
                return true;
            };
            await FileAction(concurrent,concurrent.Save);
            Test("F01 覆盖确认期间另一写入者提交，锁内复核失效", () =>
                Check(concurrent.Status.Contains("已变化") && store.Open(null).Devices.Single().Id==b.Id));
            Test("F01 相同长度和时间的改写、仅备份变化、删除主文件均拒绝", () =>
            {
                foreach (var file in new[] { path,backup })
                {
                    var version=store.Inspect();
                    var bytes=File.ReadAllBytes(file);
                    var time=File.GetLastWriteTimeUtc(file);
                    var mutated=bytes.ToArray();
                    mutated[0]=(byte)'!';
                    File.WriteAllBytes(file,mutated);
                    File.SetLastWriteTimeUtc(file,time);
                    Reject(()=>store.Save(Set(a),null,version));
                    Check(File.ReadAllBytes(file).SequenceEqual(mutated));
                    File.WriteAllBytes(file,bytes);
                }
                var initial=store.Inspect();
                File.Move(path,path+".moved");
                Reject(()=>store.Save(Set(a),null,initial));
                Check(!File.Exists(path));
                File.Move(path+".moved",path);
            });

            var source=File.ReadAllText(path);
            var goodBackup=Image(backup);
            foreach (string field in new[] { "Kind","Channel","Direction","Fault" })
            {
                Test($"F03 {field} 拒绝数字、组合、未知、重复、缺项、空值和异常文本", () =>
                {
                    foreach (var invalid in new object?[] { 0,"0","无响应, 超时","未知", "重复","缺项",null,""," ","尾空格","换行","控制字符",true })
                    {
                        var json=JsonNode.Parse(source)!;
                        var device=json["Devices"]![0]!;
                        var row=(field is "Kind" or "Fault" ? device : device["Ports"]![0]!).AsObject();
                        string value=row[field]!.GetValue<string>();
                        if (invalid is "缺项") row.Remove(field);
                        else row[field]=JsonValue.Create(invalid switch
                        {
                            "重复" => $"{value}, {value}", "尾空格" => value+" ", "换行" => value+"\n",
                            "控制字符" => value+"\0", _ => invalid
                        });
                        File.WriteAllText(path,json.ToJsonString());
                        Reject(()=>store.Open(null));
                        Check(goodBackup==Image(backup));
                    }
                });
            }
            var badEnum=JsonNode.Parse(source)!;
            badEnum["Devices"]![0]!["Fault"]="无响应, 超时";
            foreach (var (label,bad) in new[] { ("损坏","{"), ("旧版",source.Replace("\"Version\":1","\"Version\":0")),
                ("未来版本",source.Replace("\"Version\":1","\"Version\":2")), ("组合枚举",badEnum.ToJsonString()) })
            {
                File.WriteAllText(path,bad);
                var invalid=Image(path);
                var prior=model.Devices;
                await FileAction(model,model.Open);
                Check(model.Status.Contains("文件操作失败") && ReferenceEquals(prior,model.Devices));
                await FileAction(model,model.Recover);
                Check(model.FileState==ConfigurationState.备份恢复 && Image(path)==invalid);
                await FileAction(model,model.Save);
                Test($"F01/F03 {label}不能替换内存或进入备份，保留异常原件", () =>
                {
                    Check(model.FileState==ConfigurationState.已保存 && Image(backup)==goodBackup);
                    Check(Directory.GetFiles(folder,"*.old").Any(f=>Image(f).Bytes==invalid.Bytes));
                    Check(store.Open(null).Devices[0].Id==model.Devices[0].Id);
                });
            }
            await UnlinkReview(root.FullName);
        }
        finally { root.Delete(true); }
    }

    private static async Task UnlinkReview(string root)
    {
        Guid group = Guid.NewGuid();
        var version = new ProjectVersion(Guid.NewGuid(),1);
        var view = new ProjectView(version, ImmutableDictionary<Guid,GroupReference>.Empty
            .Add(group,new(group,"1/1/1","1.001")));
        var a = Bind(Bind(Make(),0,"1/1/1",group),1,"1/1/2");
        var b = Bind(Make(n:2),0,"1/1/1",group);
        var store = new ConfigurationStore(Path.Combine(root,"unlink"));
        var config = Set(a,b) with { Project=version };
        store.Save(config,view);
        ReadOnlyContext Context()
        {
            var snapshot=view;
            return new(snapshot,()=>ReferenceEquals(view,snapshot));
        }
        using var model=new SimulationViewModel(Context,new(),store);
        await FileAction(model,model.Open);
        var before=store.Inspect();
        view=view with { Version=version with { Revision=2 } };
        model.Start.Execute(null);
        Check(!model.Active && model.Status.Contains("修订"));
        model.Confirm = _ => false;
        model.Unlink.Execute(null);
        Test("S01 两设备旧修订禁止启动，拒绝解除不改内存与磁盘", () =>
            Check(model.Devices.All(d=>d.Ports[0].ProjectGroup==group) && before==store.Inspect()));
        model.Confirm = msg=>msg.Contains("修订已变化") && msg.Contains(a.Name) && msg.Contains(b.Name);
        model.Unlink.Execute(null);
        Check(!model.CanUnlink && model.CanSave);
        await FileAction(model,model.Save);
        var standalone=store.Open(null);
        Test("S01 批量解除只清引用地址，保留独立绑定和全部身份", () =>
        {
            Check(standalone.Project==null && standalone.Devices.All(d=>d.Ports[0] is { Group:"",ProjectGroup:null }));
            Check(standalone.Devices[0].Ports[1].Group=="1/1/2" && standalone.Devices.Zip(config.Devices)
                .All(pair=>pair.First.Id==pair.Second.Id && pair.First.Ports.Select(p=>p.Id).SequenceEqual(pair.Second.Ports.Select(p=>p.Id))));
            Check(Directory.GetFiles(Path.Combine(root,"unlink","VirtualDevices"),"*.old").Length==1);
        });
        model.Edit.Execute(null);
        model.Draft!.Ports[0].Group="1/1/1";
        model.Draft.Ports[0].FromProject=true;
        model.Apply.Execute(null);
        model.Start.Execute(null);
        Test("S01 用户重新选择后仅新绑定对象引用当前版本，可启动且可删除", () =>
        {
            Check(model.Active && model.Devices[0].Ports[0].ProjectGroup==group && model.Devices[1].Ports[0].ProjectGroup==null);
            model.Confirm = _=>true;
            model.Delete.Execute(null);
            Check(!model.Active && model.Devices.Single().Id==b.Id && !model.CanUnlink);
        });
    }
}
