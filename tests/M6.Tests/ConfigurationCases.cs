using Knx.Projects;
using Knx.Application;
using System.Text.Json;
using System.Text;
using System.Security.Cryptography;

internal static partial class Program
{
    private static void ConfigurationCases(Action<string> pass)
    {
        void Fail(Action operation)
        {
            try { operation(); }
            catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return; }
            throw new Exception("应拒绝的操作成功");
        }
        string path=FilePath("生命周期.knxwork"), package=FilePath("生命周期.knxprod");
        string archive=path+".v2-archive", backup=path+".bak", folder=FilePath("生命周期库");
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml()));
        var editor=Manual(path);
        CheckedProject P()=>editor.Current!;
        void Apply(ProjectDraft change)=>editor.Apply(change,true);
        Guid device=P().Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        var line=P().Get(device).Parent;
        var retired=Insert(editor,Kind.设备,"退役",line,2);
        Apply(editor.Delete(retired));
        var middle=Insert(editor,Kind.中组,"中",Insert(editor,Kind.主组,"主").Id);
        var group=Insert(editor,Kind.组地址,"灯",middle.Id,1);
        Apply(editor.Edit(group with {Dpt="1.001"}));
        editor.Save();
        var data=P().Data;
        string origin=ManualDeviceEvidence.FileName(data.Id);
        var original=File.ReadAllBytes(path);
        var receipt=File.ReadAllBytes(origin);
        var list=File.ReadAllBytes(origin+".retired");
        var previous=File.ReadAllBytes(backup);
        var oldReceipt=File.ReadAllBytes(origin+".bak");
        bool Equal(string file,byte[] expected)=>File.ReadAllBytes(file).SequenceEqual(expected);
        Check(!File.ReadAllText(path).Contains("Configurations") && !JsonSerializer.Serialize(data).Contains("Configurations"));
        var legacy = new {data.Id,data.Revision,data.Name,data.Notes,data.Nodes,data.Links};
        Check(JsonSerializer.Serialize(data)==JsonSerializer.Serialize(legacy));
        editor.Save();
        Check(Equal(path,original) && Equal(origin,receipt));
        pass("v2 旧字段、摘要及手建凭据逐字节兼容");
        var db=ProductLibrary.Open(folder);
        db=db.Commit(db.PreviewImport(package),true);
        db=db.Commit(db.PreviewBind(P(),device,db.Entries.Single()),true,P());
        const string obj="APP_O-1";
        DeviceDraft Open()=>DeviceDraft.Open(P(),P().Get(device),db,package);
        var draft=Open().Set("S","42").Flag(obj,"WriteFlag",false).Associate(obj,P().Get(group.Id),true);
        var preview=editor.Configure(draft);
        editor.Apply(preview,false);
        Check(!editor.Dirty && Equal(path,original) && !Directory.Exists(archive));
        Apply(preview);
        Check(editor.NeedsUpgrade && editor.UpgradePreview.Contains("v2 → v3"));
        Fail(()=>editor.Save());
        Fail(()=>editor.Save(FilePath("绕过.knxwork")));
        Check(Equal(path,original) && !Directory.Exists(archive));
        pass("首次升级预览、取消及另存绕过拒绝");
        void Upgrade()=>editor.Save(confirmUpgrade:true);
        File.Delete(origin);
        Fail(Upgrade);
        File.WriteAllBytes(origin,receipt);
        File.WriteAllText(origin+".retired","损坏");
        Fail(Upgrade);
        File.WriteAllBytes(origin+".retired",list);
        File.WriteAllBytes(origin+".bak",receipt);
        Fail(Upgrade);
        File.WriteAllBytes(origin+".bak",oldReceipt);
        Check(Equal(path,original) && editor.Dirty);
        pass("主凭据缺失、退役清单损坏及上版凭据错配拦截");
        Directory.CreateDirectory(archive);
        File.WriteAllText(Path.Combine(archive,"SHA256.txt"),"不覆盖");
        Fail(Upgrade);
        Check(File.ReadAllText(Path.Combine(archive,"SHA256.txt"))=="不覆盖" && Equal(path,original));
        Directory.Delete(archive,true);
        File.WriteAllText(path+".lock","占用");
        Fail(Upgrade);
        File.Delete(path+".lock");
        using (File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)) Fail(Upgrade);
        File.AppendAllText(path," ");
        Fail(Upgrade);
        File.WriteAllBytes(path,original);
        Check(Equal(backup,previous));
        pass("独立存档冲突、锁、原件占用及并发修改");
        Upgrade();
        Check(!editor.NeedsUpgrade && !editor.Dirty && ProjectStore.Read(path).Data.Devices.Length==1);
        void Preserved()
        {
            foreach (var (name,bytes) in new[]{("original.knxwork",original),("Origins.json",receipt),
                ("Origins.json.retired",list),("original.knxwork.bak",previous),("Origins.json.bak",oldReceipt)})
                Check(Equal(Path.Combine(archive,name),bytes));
        }
        Preserved();
        pass("升级成功，原件、主凭据、退役清单和上版成套保全");
        string bad=FilePath("v3错误.knxwork");
        void Bad(int version,string json)
        {
            string digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            File.WriteAllText(bad,$$"""{"Version":{{version}},"Digest":"{{digest}}","Project":{{json}}}""");
            Fail(()=>ProjectStore.Read(bad));
        }
        string Json(byte[] bytes)=>JsonDocument.Parse(bytes).RootElement.GetProperty("Project").GetRawText();
        var v3=File.ReadAllBytes(path);
        var payload=Json(v3);
        Bad(2,payload);
        Bad(3,Json(original));
        Bad(3,payload.Replace("\"Order\":1","\"Order\":0"));
        Bad(3,payload.Replace("\"Enabled\":false","\"Enabled\":false,\"Extra\":1"));
        Bad(3,payload.Replace("\"Enabled\":false","\"Enabled\":false,\"Enabled\":true"));
        Bad(3,payload.Replace("\"Bits\":1","\"Bits\":8"));
        pass("重算摘要后拒绝混版、未知、重复、顺序和位宽错误");
        editor.Open(path);
        Check(Open().Value("S")=="42" && Open().Effective(obj,"WriteFlag")=="Disabled" &&
            Open().Links.Single()==(obj,group.Id) && P().Data.Links.Length==0);
        Fail(()=>editor.Delete(P().Get(group.Id)));
        Fail(()=>editor.Edit(P().Get(group.Id) with {Dpt="5.001"}));
        Check(P().References(group.Id).Contains(obj));
        pass("重开原值、反向引用、组地址保护及来源隔离");
        editor.Save();
        Check(Equal(path,v3) && Equal(backup,original));
        Apply(editor.Configure(Open().Set("S","43")));
        editor.Save();
        Check(Equal(backup,v3) && Open().Value("S")=="43");
        var changed=File.ReadAllBytes(path);
        editor.Save();
        Check(Equal(path,changed) && Equal(backup,v3));
        pass("仅参数变化轮换与重复保存去重");
        Apply(editor.Configure(Open().Set("R","0")));
        editor.Save();
        Check(Open().Suspended.Count==1);
        Apply(editor.Configure(Open().Set("R","1")));
        editor.Save();
        Check(Open().Suspended.Count==1);
        Apply(editor.Configure(Open().Associate(obj,P().Get(group.Id),false).Associate(obj,P().Get(group.Id),true)));
        editor.Save();
        Check(Open().Suspended.Count==0);
        pass("失效关系跨重开保留，显式重新关联后解除隔离");
        Apply(editor.ClearConfiguration(Open()));
        editor.Save();
        Check(ProjectStore.Read(path).Data.Configurations!.Items.IsEmpty);
        Apply(editor.Undo());
        Apply(editor.Undo());
        Apply(editor.Undo());
        editor.Save();
        Check(Open().Value("R")=="0" && Open().Suspended.Count==1);
        pass("清空保留 v3，连续撤销恢复覆盖与关联");
        Apply(editor.Delete(P().Get(device)));
        editor.Save();
        Check(P().Data.Devices.IsEmpty);
        Fail(()=>editor.Add(new Node(device,Kind.设备,"重用",line,1)));
        Apply(editor.Undo());
        editor.Save();
        Check(Open().Value("S")=="43");
        pass("删除撤销及设备标识退役保护");
        var saved=Open();
        var modify=editor.Configure(saved.Set("R","1"));
        var source=File.ReadAllBytes(package);
        File.Delete(package);
        Fail(()=>Apply(modify));
        Fail(()=>Open());
        Check(P().Data.Configuration(device)!.Describe().Contains("43"));
        File.WriteAllText(package,"错误");
        Fail(()=>Apply(modify));
        File.WriteAllBytes(package,source);
        var clone=P().Data.Configuration(device)!;
        Fail(()=>saved.Sheet.CheckStored(clone with {Fingerprint=new string('0',64)}));
        Fail(()=>saved.Sheet.CheckStored(clone with {Parameters=[new("S","L","500")]}));
        pass("缺包、错包、定义冲突、非法值保留原配置");
        Apply(modify);
        File.Move(origin+".retired",origin+".hold");
        Directory.CreateDirectory(origin+".retired");
        editor.Save();
        Check(editor.OriginWarning!="" && ProjectStore.Read(path).Data.Configuration(device)!=null);
        Fail(()=>Open());
        Directory.Delete(origin+".retired");
        File.Move(origin+".hold",origin+".retired");
        editor.Save();
        Check(editor.OriginWarning=="" && Open().Value("R")=="1");
        pass("替换成功后清单写入失败，拒绝绑定并同会话重试");
        string copy=FilePath("v3副本.knxwork");
        var id=P().Data.Id;
        editor.Save(copy);
        Check(id!=P().Data.Id && P().Data.Devices.Length==1 && db.Binding(P(),device)==null);
        Fail(()=>Open());
        Fail(()=>db.PreviewBind(P(),device,db.Entries.Single()));
        var rebind=db.PreviewBind(P(),device,db.Entries.Single(),package);
        db=db.Commit(rebind,true,P());
        Check(Open().Value("S")=="43");
        pass("另存独立身份，拒绝自动继承，原包复核并确认后重绑");
        editor.Open(backup,recover:true);
        Check(P().Data.Id!=id && P().Data.Devices.Length==1 && db.Binding(P(),device)==null);
        Fail(()=>Open());
        editor.Save(FilePath("v3恢复.knxwork"));
        Preserved();
        pass("备份恢复身份隔离，升级存档未随轮换改变");
        editor.Open(path);
        var current=Open();
        var alternate=FilePath("新版.knxprod");
        var newer=Fixture.ParameterXml().Replace("APP","NEXT").Replace("HP","HP2")
            .Replace("ApplicationVersion=\"9\"","ApplicationVersion=\"10\"").Replace("温度","温度2");
        Fixture.Zip(alternate,("M-1/Hardware.xml",newer));
        var newerDb=db.Commit(db.PreviewImport(alternate),true);
        Fail(()=>newerDb.PreviewBind(P(),device,newerDb.Entries.Single(e=>e.Key.Version==10),alternate));
        Fail(()=>editor.Configure(current.Set("S","5")));
        Check(newerDb.Binding(P(),device)!.Key.Version==9 && P().Data.Configuration(device)!.Key.Version==9);
        pass("换版及库文件变化拒绝，原固定版本和实例不变");
        var priorBytes=File.ReadAllBytes(path);
        var oversized=FilePath(new string('v',222)+".knxwork");
        Fail(()=>editor.Save(oversized));
        Check(!File.Exists(oversized) && Equal(path,priorBytes) && editor.FileName==path);
        pass("另存临时文件名超限，原件和编辑会话保持");
        Apply(editor.Info("替换故障",""));
        File.Move(backup,backup+".hold");
        Directory.CreateDirectory(backup);
        Fail(()=>editor.Save());
        Check(Equal(path,priorBytes) && editor.Dirty);
        Directory.Delete(backup);
        File.Move(backup+".hold",backup);
        if (OperatingSystem.IsWindows())
        {
            using var reader=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            Fail(()=>editor.Save());
            Check(Equal(path,priorBytes) && editor.Dirty);
        }
        editor.Save();
        Check(!editor.Dirty && Equal(backup,priorBytes));
        pass("备份路径受阻、替换保护及解除占用后重试");
        var archived=Path.Combine(archive,"original.knxwork");
        var frozen=ProjectStore.Read(archived);
        Fail(()=>ProjectStore.Save(archived,frozen.Data with { Name="改写" },frozen.Stamp));
        Preserved();
        pass("存档内原始工程禁止普通保存改写");
        DependencyCheck();
        pass("解决方案 24 工程 45 条引用无环，原 22/40 及 19/34 均保留");
    }

    private static void DependencyCheck()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root!=null && !File.Exists(Path.Combine(root.FullName,"KNX-Simulator.slnx"))) root=root.Parent;
        if (root==null) throw new InvalidOperationException("找不到解决方案，不能核查依赖。");
        var projects = System.Xml.Linq.XDocument.Load(Path.Combine(root.FullName,"KNX-Simulator.slnx"))
            .Descendants("Project").Select(x=>Path.GetFullPath(x.Attribute("Path")!.Value,root.FullName)).ToArray();
        var edges=projects.ToDictionary(path=>path,path=>System.Xml.Linq.XDocument.Load(path)
            .Descendants("ProjectReference").Select(x=>Path.GetFullPath(x.Attribute("Include")!.Value,Path.GetDirectoryName(path)!)).ToHashSet());
        Check(edges.Count==24 && edges.Values.Sum(v=>v.Count)==45);
        static bool BeforeLinkage(string path) => Path.GetFileName(path) is not
            ("Knx.Linkage.csproj" or "M15.Tests.csproj");
        var previous=edges.Where(e=>BeforeLinkage(e.Key)).ToArray();
        Check(previous.Length==22 && previous.Sum(e=>e.Value.Count(BeforeLinkage))==40);
        static bool Original(string path) => BeforeLinkage(path) && Path.GetFileName(path) is not
            ("Knx.Events.csproj" or "Knx.Simulation.csproj" or "M14.Tests.csproj");
        var original=edges.Where(e=>Original(e.Key)).ToArray();
        Check(original.Length==19 && original.Sum(e=>e.Value.Count(Original))==34);
        foreach (var (path,refs) in edges)
        {
            Check(refs.All(edges.ContainsKey));
            var name = Path.GetFileName(path);
            if (name=="Knx.Events.csproj") Check(refs.Count==0);
            if (name=="Knx.Simulation.csproj") Check(refs.Select(Path.GetFileName).SequenceEqual(["Knx.Events.csproj"]));
            if (name=="Knx.Linkage.csproj")
                Check(refs.Select(Path.GetFileName).ToHashSet().SetEquals(["Knx.Application.csproj","Knx.Simulation.csproj"]));
            if (name=="M15.Tests.csproj")
                Check(refs.Select(Path.GetFileName).ToHashSet().SetEquals(["Knx.Linkage.csproj","Knx.Offline.csproj"]));
            if (BeforeLinkage(path))
                Check(refs.Where(r=>!BeforeLinkage(r)).All(r=>name=="Knx.Desktop.csproj" && Path.GetFileName(r)=="Knx.Linkage.csproj"));
            if (Original(path))
                Check(refs.Where(r=>BeforeLinkage(r) && !Original(r)).All(r=>(name,Path.GetFileName(r)) is
                    ("Knx.ViewModels.csproj","Knx.Events.csproj") or ("Knx.Desktop.csproj","Knx.Simulation.csproj")));
            if (name.StartsWith("Knx.")) Check(refs.All(r=>Path.GetFileName(r).StartsWith("Knx.")));
            if (Path.GetFileName(path) is "Knx.Projects.csproj" or "Knx.Core.csproj") Check(refs.Count==0);
            if (Path.GetFileName(path)=="Knx.Application.csproj")
                Check(refs.Select(Path.GetFileName).ToHashSet().SetEquals(["Knx.Projects.csproj","Knx.Core.csproj","Knx.Diagnostics.csproj"]));
        }
        while (edges.Count!=0)
        {
            var ready=edges.Where(e=>e.Value.Count==0).Select(e=>e.Key).ToArray();
            Check(ready.Length>0);
            foreach (var item in ready) edges.Remove(item);
            foreach (var refs in edges.Values) refs.ExceptWith(ready);
        }
    }
}
