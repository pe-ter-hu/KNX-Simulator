using Knx.Projects;
using Knx.Application;
using Knx.ViewModels;
using Knx.Core.Contracts;
using Knx.Diagnostics;

internal static partial class Program
{
    private static void ProductSample(string path)
    {
        string folder = FilePath("样本-"+Path.GetFileNameWithoutExtension(path));
        var db = ProductLibrary.Open(folder);
        var draft = db.PreviewImport(path);
        db = db.Commit(draft,true);
        var entry = ProductLibrary.Open(folder).Entries.Single();
        var fields = db.Fields(db.Entries.Single());
        Console.WriteLine($"{entry.Source} {entry.Digest} {entry.Schema} {entry.Label} {entry.Key.HardwareVersion} {entry.Limit} "+
            string.Join(" ",fields.GroupBy(f=>f.Kind).Select(g=>$"{g.Key} {g.Count()}")));
        if (entry.Digest == "1227C078C9B77CD4E254ED4F3088C011FC02ACC69DE3B3809B3E051D068C410F")
            Check(entry.Key is {Maker:"M-00FA",Version:121,HardwareVersion:"0"} && entry.Category == "Geräte" &&
                fields.Count(f=>f.Kind=="ComObject")==4 && fields.Count(f=>f.Kind=="Parameter")==5);
        Check(!db.PreviewImport(path).Changes);
    }

    private static async Task ProductCases()
    {
        int count = 0;
        void Pass(string name) => Console.WriteLine($"M10 通过 {++count}  {name}");
        void Reject(Action act,string reason="")
        {
            try { act(); }
            catch(Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or InvalidOperationException)
            {
                Check(e.Message.Contains(reason),e.Message);
                return;
            }
            throw new Exception("未拒绝 "+reason);
        }
        string home = FilePath("库"), path = FilePath("产品.knxprod"), store = Path.Combine(home,"products.json");
        string backup = FilePath("版本.knxlib"), work = FilePath("绑定.knxwork");
        string Xml(string maker="M-1",string id="APP",int v=9) => Fixture.Xml($"""
        <ManufacturerData><Manufacturer RefId="{maker}" Name="演示 Ω">
        <Catalog><CatalogSection Name="开关🌱"><CatalogItem ProductRefId="P" Hardware2ProgramRefId="HP{id}"/></CatalogSection></Catalog>
        <Hardware><Hardware Id="H" VersionNumber="2"><Products>
        <Product Id="P" Text="客厅灯" Model="Ax6" OrderNumber="ORD8" Series="光"/>
        </Products><Hardware2Programs><Hardware2Program Id="HP{id}">
        <ApplicationProgramRef RefId="{id}"/></Hardware2Program></Hardware2Programs></Hardware></Hardware>
        <ApplicationPrograms><ApplicationProgram Id="{id}" Name="Light" ApplicationVersion="{v}">
        <Static><ParameterTypes><ParameterType Id="T"><TypeNumber minInclusive="1" maxInclusive="8"/></ParameterType></ParameterTypes>
        <Parameters><Parameter Id="K" ParameterType="T"/></Parameters>
        <ComObjectTable><ComObject Id="D" Number="1" FunctionText="开灯" WriteFlag="Enabled" ObjectSize="1 Bit" DatapointType="DPST-1-1"/></ComObjectTable>
        <ComObjectRefs><ComObjectRef Id="{id}_O-1" RefId="D"/></ComObjectRefs></Static>
        <Dynamic/></ApplicationProgram></ApplicationPrograms></Manufacturer></ManufacturerData>
        """);
        ProductLibrary db=ProductLibrary.Open(home);
        ProductChange Preview(string xml,string maker="M-1")
        {
            Fixture.Zip(path,(maker+"/Hardware.xml",xml));
            return db.PreviewImport(path);
        }
        var draft=Preview(Xml());
        Check(!File.Exists(store) && !db.Commit(draft,false).Entries.Any() && !File.Exists(store));
        Pass("预览及拒绝零写入");
        var original=File.ReadAllBytes(path);
        db=db.Commit(draft,true);
        var item=db.Entries.Single();
        Check(original.SequenceEqual(File.ReadAllBytes(path)) && item.Category=="开关🌱" && item.MakerName=="演示 Ω" &&
            item.Key.Version==9 && item.Series=="光" && item.Model=="Ax6");
        Pass("合法包、目录、厂家原文与 Unicode");
        Check(new[]{"客厅","ax6","ord8","LIGHT","Ω","🌱"}.All(item.Matches) && !item.Matches("暗"));
        Pass("多字段检索");
        Check(db.Fields(item).Any(f=>f.Attributes.Contains("minInclusive")) && db.Fields(item).Any(f=>f.Attributes.Contains("WriteFlag")));
        Pass("静态约束、功能文本与标志");
        Check(!db.PreviewImport(path).Changes && !File.Exists(store+".bak"));
        Pass("重复包不写库");
        Fixture.Zip(path,("M-1/Other.xml",Xml()));
        Check(db.PreviewImport(path) is {Changes:false} duplicate && duplicate.Report.Contains("异包等价"));
        Pass("重打包等价去重");
        var good=File.ReadAllBytes(store);
        foreach (var flag in new[]{"WriteFlag","ReadFlag","CommunicationFlag","TransmitFlag","UpdateFlag","ReadOnInitFlag",
            "Priority","FunctionText","TextParameterRefId","ObjectSize","DatapointType","Extra","xmlns:q=\"urn:t\" q:WriteFlag"})
        {
            string attr = flag+"=\"Disabled\"";
            var candidate=Xml().Replace("<ComObjectRefs>",$"<ComObjectRefs><ComObjectRef Id=\"O-1\" RefId=\"D\" {attr}/>");
            Reject(()=>Preview(candidate),"引用歧义");
            Reject(()=>Preview(Xml().Replace("Id=\"APP_O-1\"","Id=\"APP_O-1\" "+attr)),"冲突");
            Pass("长短候选与同版内容冲突 "+flag);
        }
        Check(Preview(Xml().Replace("APP","OTHER").Replace("<ComObjectRefs>","<ComObjectRefs><ComObjectRef Id=\"O-1\" RefId=\"D\" WriteFlag=\"Enabled\"/>")).Changes);
        Pass("同定义真实继承等价");
        foreach(var (a,b,reason) in new[]{
            ("ApplicationVersion=\"9\"","","版本缺失"),("ApplicationVersion=\"9\"","ApplicationVersion=\"256\"","非法"),
            ("<ApplicationProgramRef ","<ApplicationProgramRef ApplicationVersion=\"5\" ","冲突"),
            ("RefId=\"D\"","RefId=\"missing\"","缺少定义"),("ProductRefId=\"P\"","ProductRefId=\"Q\"","目录"),
            ("RefId=\"APP\"","RefId=\"other\"","引用"),("Id=\"H\"","Id=\"M-2_H-1\"","归属"),
            ("<Static>","<Static IsProtected=\"true\">","受保护"),("minInclusive=\"1\"","minInclusive=\"3\"","冲突")})
        {
            Reject(()=>Preview(Xml().Replace(a,b)),reason);
            Pass(reason+" · "+a);
        }
        Reject(()=>Preview(Xml("M-2")),"厂家目录");
        Reject(()=>Preview(Xml(id:"M-2_A-0000-09-0000")),"版本");
        Check(good.SequenceEqual(File.ReadAllBytes(store)));
        Pass("厂家与应用长标识矛盾，库字节不变");
        var multi=Xml().Replace("</Products>","<Product Id=\"Q\"/></Products>")
            .Replace("</CatalogSection>","<CatalogItem ProductRefId=\"Q\" Hardware2ProgramRefId=\"HPAPP\"/></CatalogSection>");
        db=db.Commit(Preview(multi),true);
        Check(db.Entries.Length==2 && db.Entries.Select(x=>x.ProgramHash).Distinct().Count()==1);
        Pass("同硬件多产品共享应用");
        db=db.Commit(Preview(Xml("M-2"),"M-2"),true);
        Check(db.Entries.Count(e=>e.OrderNumber=="ORD8" && e.Name=="客厅灯")==2);
        Pass("跨厂家同名同型号同订货号");
        var port = new Port();
        await using var w = new OnlineWorkspace(port,new(Transport.Usb,"usb"));
        w.Connect();
        var stream=await port.Ready;
        await WaitForRecording(w);
        w.Record(MonitorKind.Group,true);
        w.Record(MonitorKind.Bus,true);
        var session=w.Projects;
        await session.LoadAsync(A);
        var raw=Convert.FromHexString("2900BCE011010A03010081");
        stream.Deliver(Direction.RX,RawFormat.cEMI,raw,0,raw.Length);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while(w.Group.Appended!=1 || w.Bus.Appended!=1) await Task.Delay(2,deadline.Token);
        var editor=session.Editor;
        editor.Create("住宅");
        Node Add(Kind kind,Guid parent=default)
        {
            var n=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,kind is Kind.建筑 or Kind.楼层 or Kind.房间 ? 0 : 1);
            editor.Apply(editor.Add(n),true);
            return editor.Current!.Get(n.Id);
        }
        var room=Add(Kind.房间,Add(Kind.楼层,Add(Kind.建筑).Id).Id);
        var unit=Add(Kind.设备,Add(Kind.线路,Add(Kind.区域).Id).Id);
        editor.Save(work);
        var p=editor.Current!;
        var before=session.Current;
        db.Backup(backup);
        ProductEntry First() => db.Entries.Single(e=>e.Key is {Maker:"M-1",Product:"P",Version:9});
        draft=db.PreviewBind(p,unit.Id,First());
        Check(db.Commit(draft,false,p).Pins.Length==0);
        Reject(()=>db.Commit(draft,true,new CheckedProject(p.Data)),"失效");
        db=db.Commit(draft,true,p);
        Check(db.Binding(p,unit.Id)?.Key==item.Key && ReferenceEquals(before,session.Current) && !editor.Dirty);
        Pass("绑定确认、拒绝过期工程与索引隔离");
        Reject(()=>db.PreviewRemove(First()),"固定");
        Reject(()=>db.PreviewRestore(backup),"固定");
        Pass("禁止删除或恢复丢失绑定");
        var oldStore=db;
        draft=Preview(Xml(id:"APP10",v:10));
        Check(draft.Report.Contains("已固定 1") && db.Entries.Length==3);
        db=db.Commit(draft,true);
        Check(db.Binding(p,unit.Id)?.Key.Version==9 && db.Entries.Length==4);
        Reject(()=>oldStore.Commit(draft,true),"变化");
        Pass("新版本共存、旧引用保护及并发写入");
        Reject(()=>db.PreviewBind(p,unit.Id,db.Entries.Single(e=>e.Key.Version==10)),"不兼容");
        Reject(()=>db.PreviewBind(p,unit.Id,db.Entries.Single(e=>e.Key.Maker=="M-2")),"不兼容");
        Pass("对象标识变化、跨厂换绑拒绝");
        editor.Apply(editor.Edit(unit with {Number=2,Location=room.Id}),true);
        editor.Save();
        editor.Open(work);
        db=ProductLibrary.Open(home);
        Check(db.Binding(editor.Current!,unit.Id)?.Key==item.Key && editor.Current!.Get(unit.Id).Location==room.Id);
        Pass("设备改址移动并保存重开");
        editor.Save(FilePath("另存.knxwork"));
        Check(db.Binding(editor.Current!,unit.Id)==null);
        Pass("工程副本不继承原绑定");
        var linked=FilePath("内嵌.knxproj");
        Fixture.ImportFile(linked);
        var source=editor.PreviewImport(linked).Source.Candidate;
        var imported=new CheckedProject(source);
        var id=source.Links.First().Device;
        Reject(()=>db.PreviewBind(imported,id,First(),linked),"冲突");
        Pass("内嵌定义冲突");
        using(var archive=System.IO.Compression.ZipFile.OpenRead(linked))
        using(var reader=new StreamReader(archive.GetEntry("M-1/Hardware.xml")!.Open()))
            Fixture.Zip(path,("M-1/Hardware.xml",reader.ReadToEnd()));
        var pair=ProductLibrary.Open(FilePath("配套"));
        pair=pair.Commit(pair.PreviewImport(path),true);
        pair=pair.Commit(pair.PreviewBind(imported,id,pair.Entries.Single(),linked),true,imported);
        Check(pair.Binding(imported,id)?.Key.Product=="P");
        Pass("同源合成工程逐关联复核");
        var saved=FilePath("完整.knxlib");
        db.Backup(saved);
        Reject(()=>db.Backup(saved));
        var bak=File.ReadAllBytes(store+".bak");
        var bytes=File.ReadAllBytes(store);
        File.WriteAllText(store,"broken");
        var damaged=ProductLibrary.Open(home);
        Check(damaged.Problem!="" && editor.Current!=null);
        db=damaged.Commit(damaged.PreviewRestore(saved),true);
        Check(bytes.SequenceEqual(File.ReadAllBytes(store)) && bak.SequenceEqual(File.ReadAllBytes(store+".bak")));
        Pass("损坏恢复与有效备份保护");
        draft=Preview(Xml(id:"APP11",v:11));
        using(var locked=File.Open(store+".lock",FileMode.Open,FileAccess.Write,FileShare.None))
            Reject(()=>db.Commit(draft,true));
        Reject(()=>db.Commit(draft,true,token:new CancellationToken(true)));
        File.WriteAllText(path,"changed");
        Reject(()=>db.Commit(draft,true),"来源");
        Check(bytes.SequenceEqual(File.ReadAllBytes(store)) && bak.SequenceEqual(File.ReadAllBytes(store+".bak")));
        Pass("写入失败、取消、源文件变化保留双份快照");
        Reject(()=>db.PreviewImport(path),"截断");
        Fixture.Zip(path,("../bad.xml",Xml()));
        Reject(()=>db.PreviewImport(path),"路径");
        using(var large=File.Create(path)) large.SetLength(33*1024*1024);
        Reject(()=>db.PreviewImport(path),"32 MiB");
        Reject(()=>db.PreviewImport(Product,new CancellationToken(true)));
        Pass("非法路径、截断、大包及解析取消");
        var vm=new ProductViewModel(editor,home);
        vm.Reload.Execute(null); await vm.Pending;
        vm.Maker=vm.Makers.Single(m=>m.StartsWith("M-1"));
        vm.Category="开关🌱"; vm.Version="10"; vm.Query="Ax6"; vm.State="静态可绑定";
        Check(vm.Results.Single().Key.Version==10);
        Pass("厂家、分类、应用版本和状态筛选");
        foreach(var page in new[]{w.Group,w.Bus}) Check(page.Visible().Single().Interpretation.TargetName=="甲灯");
        Check(port.Sends==0 && w.Tx==0 && w.Rx==1 && w.Dropped==0);
        Pass("模拟在线双页历史不变，零隐式发送");
        Check(typeof(ProductLibrary).Assembly.GetReferencedAssemblies().All(a=>!a.Name!.StartsWith("Knx.")));
        Pass("产品模块不依赖驱动或扩展");
        var update=Preview(Xml(id:"APP12",v:12).Replace("APP12_O-1","APP_O-1"));
        db=db.Commit(update,true);
        editor.Open(work);
        var active=editor.Current!;
        var replace=db.PreviewBind(active,unit.Id,db.Entries.Single(e=>e.Key.Version==12));
        Check(replace.Report.Contains("关联 0") && db.Commit(replace,false,active).Binding(active,unit.Id)?.Key.Version==9);
        db=db.Commit(replace,true,active);
        Check(db.Binding(active,unit.Id)?.Key.Version==12 && !editor.Dirty);
        Pass("无关联且静态字段等价时升级预览、取消及确认");
        var clone=db.Entries.Single(e=>e.Key.Version==10);
        db=db.Commit(db.PreviewRemove(clone),true);
        Check(!db.Entries.Contains(clone));
        Pass("删除未绑定版本");
        var copy=FilePath("空文件");
        Directory.CreateDirectory(copy);
        var empty=Path.Combine(copy,"products.json");
        File.WriteAllBytes(empty,[]);
        var broken=ProductLibrary.Open(copy);
        Check(broken.Problem!="");
        var recovered=broken.Commit(broken.PreviewRestore(saved),true);
        Check(recovered.Binding(active,unit.Id)?.Key.Version==9);
        Pass("零字节库恢复，显式核对备份固定版本");
        string legacy=FilePath("迁移");
        Directory.CreateDirectory(legacy);
        var oldFile=Path.Combine(legacy,"products.json");
        var v1=System.Text.Json.JsonSerializer.SerializeToElement(new {Entries=Array.Empty<ProductEntry>(),Programs=Array.Empty<ProductProgram>()});
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(v1.GetRawText())));
        var sourceBytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {Version=1,Digest=hash,Data=v1});
        File.WriteAllBytes(oldFile,sourceBytes);
        var v1db=ProductLibrary.Open(legacy);
        Check(!File.Exists(oldFile+".v1.bak"));
        v1db=v1db.Commit(v1db.PreviewImport(Product),true);
        Check(v1db.Entries.Single().Key.Version==7 && File.ReadAllBytes(oldFile+".v1.bak").SequenceEqual(sourceBytes));
        Pass("合成目录 v1 首次写入前备份及 v2 重开");
        File.WriteAllText(store+".abandoned.tmp","crash");
        Check(ProductLibrary.Open(home).Binding(active,unit.Id)?.Key.Version==12);
        Pass("中断遗留临时文件不参与加载");
        Check(!Preview(Xml().Replace("Text=\"客厅灯\" Model=\"Ax6\"","Model=\"Ax6\" Text=\"客厅灯\"")).Changes);
        Pass("属性顺序变化不重复入库");
        var other=Xml(id:"HV3",v:13).Replace("Id=\"H\"","Id=\"H3\"").Replace("VersionNumber=\"2\"","VersionNumber=\"3\"")
            .Replace("\"P\"","\"P3\"");
        db=db.Commit(Preview(other),true);
        Check(db.Entries.Any(e=>e.Key.HardwareVersion=="3" && e.Model=="Ax6"));
        Pass("同厂家同型号不同硬件版本");
        var staticOnly=Preview(Xml(id:"UN",v:14).Replace("<Dynamic/>","<Dynamic><ModuleInstance/></Dynamic>"));
        db=db.Commit(staticOnly,true);
        var restricted=db.Entries.Single(e=>e.Key.Version==14);
        Check(restricted.Status=="仅供查看" && restricted.Limit.Contains("模块"));
        Reject(()=>db.PreviewBind(active,unit.Id,restricted),"模块");
        Pass("未展开模块明确只读");
        var dynamicUpdate=Preview(Xml(id:"APP13",v:13).Replace("APP13_O-1","APP_O-1")
            .Replace("<Dynamic/>","<Dynamic><choose ParamRefId=\"K\"/></Dynamic>"));
        db=db.Commit(dynamicUpdate,true);
        Reject(()=>db.PreviewBind(active,unit.Id,db.Entries.Single(e=>e.Key.Version==13 && e.Key.Product=="P")),"不兼容");
        Pass("静态字段相同但动态结构不同，禁止升级");
        Reject(()=>Preview(Xml().Replace("Id=\"H\"","Id=\"M-1_H-0042-4\"")),"硬件标识");
        Pass("硬件编码与版本矛盾");
        Console.WriteLine($"M10 产品专项 {count}/{count}");
    }
}
