using System.IO.Compression;
using System.Text.Json.Nodes;
using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static ProjectEditor Manual(string target)
    {
        var editor=new ProjectSession().Editor;
        editor.Create("手建工程");
        Guid parent=default;
        foreach(var kind in new[]{Kind.区域,Kind.线路,Kind.设备})
        {
            var node=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,1);
            editor.Apply(editor.Add(node),true);
            parent=node.Id;
        }
        editor.Save(target);
        return editor;
    }

    private static void ProductRevision()
    {
        var root=Directory.CreateDirectory(FilePath("修订")).FullName;
        string PathOf(string name)=>Path.Combine(root,name);
        int total=0,passed=0;
        var failed=new List<string>();
        void Case(string number,string label,Action test)
        {
            total++;
            try {test();passed++;Console.WriteLine($"M10-{number} 通过 {label}");}
            catch(Exception e){failed.Add(number);Console.WriteLine($"M10-{number} 未通过 {label} {e.Message}");}
        }
        static void Denied(Action action,string expected="")
        {
            try {action();}
            catch(InvalidDataException e) when(e.Message.Contains(expected)){return;}
            throw new Exception("未拒绝");
        }
        static Guid Device(CheckedProject p)=>p.Data.Nodes.First(n=>n.Kind==Kind.设备).Id;
        var source=PathOf("原始.knxproj");
        var pack=PathOf("产品.knxprod");
        RevisionFixture.Unlinked(source);
        RevisionFixture.Package(pack);
        var db=ProductLibrary.Open(PathOf("导入库"));
        db=db.Commit(db.PreviewImport(pack),true);
        var work=PathOf("导入.knxwork");
        var editor=new ProjectSession().Editor;
        editor.ApplyImport(editor.PreviewImport(source),work,true);
        var device=Device(editor.Current!);
        void RejectBinding()
        {
            var p=editor.Current!;
            Check(!p.Data.Links.Any(l=>l.Device==device));
            var isolated=Directory.CreateDirectory(PathOf("导入库"+total)).FullName;
            var file=Path.Combine(isolated,"products.json");
            File.Copy(PathOf("导入库/products.json"),file);
            var instance=ProductLibrary.Open(isolated);
            var bytes=File.ReadAllBytes(file);
            Denied(()=>instance.Commit(instance.PreviewBind(p,device,instance.Entries.Single()),true,p));
            Check(bytes.SequenceEqual(File.ReadAllBytes(file)) && db.Pins.Length==0);
        }
        Case("F01-01","原备注",RejectBinding);
        void Info(string title,string notes)
        {
            editor.Apply(editor.Info(title,notes),true);
            editor.Save();
        }
        Info("客厅🌱","普通备注");
        Case("F01-02","修改备注并保存",RejectBinding);
        Info("另一个名称","");
        Case("F01-03","工程改名及空备注",RejectBinding);
        editor=new ProjectSession().Editor;
        editor.Open(work);
        Case("F01-04","独立会话重开",RejectBinding);
        var copy=PathOf("另存.knxwork");
        editor.Save(copy);
        editor.Open(copy);
        Case("F01-05","另存副本",RejectBinding);
        editor.Open(work+".bak",recover:true);
        editor.Save(PathOf("恢复.knxwork"));
        Case("F01-06","上版恢复副本",RejectBinding);
        editor.Apply(editor.Edit(editor.Current!.Get(device) with {Model=""}),true);
        editor.Save();
        Case("F01-07","清空型号",RejectBinding);
        editor.Apply(editor.Edit(editor.Current!.Get(device) with {Model="T1"}),true);
        editor.Save();
        Case("F01-08","改成同订货号",RejectBinding);
        var manualPath=PathOf("手建.knxwork");
        var hand=Manual(manualPath);
        hand.Apply(hand.Info("手建工程","ETS5 合法用户文本"),true);
        hand.Save();
        var fresh=new ProjectSession().Editor;
        fresh.Open(manualPath);
        var manual=fresh.Current!;
        Guid unit=Device(manual);
        Case("F01-09","手建保存重开且备注以 ETS5 开头",()=>
        {
            var saved=db.Commit(db.PreviewBind(manual,unit,db.Entries.Single()),true,manual);
            Check(saved.Binding(manual,unit)?.Key.Version==9);
        });
        var linked=PathOf("同源.knxproj");
        Fixture.ImportFile(linked);
        var original=new ProjectSession().Editor;
        original.ApplyImport(original.PreviewImport(linked),PathOf("同源.knxwork"),true);
        var verified=original.Current!;
        var target=Device(verified);
        Case("F01-10","有静态关联但映射冲突",()=>
            Denied(()=>db.PreviewBind(verified,target,db.Entries.Single(),linked),"冲突"));
        Case("F01-11","原工程内嵌同源链",()=>
        {
            using var archive=ZipFile.OpenRead(linked);
            using var reader=new StreamReader(archive.GetEntry("M-1/Hardware.xml")!.Open());
            Fixture.Zip(pack,("M-1/Hardware.xml",reader.ReadToEnd()));
            var pair=ProductLibrary.Open(PathOf("配套"));
            pair=pair.Commit(pair.PreviewImport(pack),true);
            pair=pair.Commit(pair.PreviewBind(verified,target,pair.Entries.Single(),linked),true,verified);
            Check(pair.Binding(verified,target)?.Key.Application=="APP");
        });

        void Mapping(int n,string title,string next,string reference="",string child="",bool allow=false,
            string first="MediumTypes=\"MT-0\"",string firstRef="")
        {
            string id=$"F02-{n:D2}";
            Case(id,title,()=>
            {
                var home=PathOf(id);
                var lib=ProductLibrary.Open(home);
                RevisionFixture.Package(pack,9,first,firstRef);
                lib=lib.Commit(lib.PreviewImport(pack),true);
                lib=lib.Commit(lib.PreviewBind(manual,unit,lib.Entries.Single()),true,manual);
                RevisionFixture.Package(pack,12,next,reference,child);
                lib=lib.Commit(lib.PreviewImport(pack),true);
                Check(lib.Entries.Length==2);
                string file=Path.Combine(home,"products.json");
                var old=File.ReadAllBytes(file);
                var bak=File.ReadAllBytes(file+".bak");
                ProductChange Change()=>lib.PreviewBind(manual,unit,lib.Entries.Single(e=>e.Key.Version==12));
                if(!allow) Denied(()=>lib.Commit(Change(),true,manual),"映射");
                else Check(lib.Commit(Change(),false,manual).Binding(manual,unit)!.Key.Version==9);
                Check(old.SequenceEqual(File.ReadAllBytes(file)) && bak.SequenceEqual(File.ReadAllBytes(file+".bak")));
                Check(ProductLibrary.Open(home).Binding(manual,unit)!.Key.Version==9);
                if(allow)
                {
                    lib.Commit(Change(),true,manual);
                    Check(ProductLibrary.Open(home).Binding(manual,unit)!.Key.Version==12);
                }
            });
        }
        const string tp="MediumTypes=\"MT-0\"";
        Mapping(1,"不同介质","MediumTypes=\"MT-2\"");
        Mapping(2,"缺失介质","");
        Mapping(3,"声明替代缺失",tp,first:"");
        Mapping(4,"未知映射属性",tp+" Vendor=\"v\"");
        Mapping(5,"应用引用属性",tp,"Extra=\"new\"");
        Mapping(6,"映射子树",tp,child:"<Extra Mode=\"1\"/>");
        Mapping(7,"等价声明、取消、确认和重开",tp,allow:true);
        Mapping(8,"均无声明","","","",true,"");
        Mapping(9,"经核实版本允许更新",tp+" ApplicationVersion=\"12\"","ApplicationVersion=\"12\"",
            allow:true,first:tp+" ApplicationVersion=\"9\"",firstRef:"ApplicationVersion=\"9\"");
        Mapping(10,"应用引用版本声明丢失",tp,firstRef:"ApplicationVersion=\"9\"");
        Mapping(11,"映射版本声明丢失",tp,first:tp+" ApplicationVersion=\"9\"");
        Mapping(12,"扩展命名空间",tp+" xmlns:x=\"urn:test\" x:Id=\"vendor\"");
        Mapping(13,"介质集合等价","MediumTypes=\"MT-2 MT-0\"",allow:true,first:"MediumTypes=\"MT-0 MT-2\"");
        Mapping(14,"硬件映射属性变更",tp+" Hash=\"changed\"",first:tp+" Hash=\"old\"");

        var location=PathOf("正常库");
        var file=Path.Combine(location,"products.json");
        var good=PathOf("正常.knxlib");
        var bad=PathOf("异常.knxlib");
        RevisionFixture.Package(pack);
        var library=ProductLibrary.Open(location);
        library=library.Commit(library.PreviewImport(pack),true);
        library=library.Commit(library.PreviewBind(manual,unit,library.Entries.Single()),true,manual);
        library.Backup(good);
        var bytes=File.ReadAllBytes(file);
        var backup=File.ReadAllBytes(file+".bak");
        var pin=library.Binding(manual,unit);
        void Protect()
        {
            Check(bytes.SequenceEqual(File.ReadAllBytes(file)) && backup.SequenceEqual(File.ReadAllBytes(file+".bak")));
            Check(ProductLibrary.Open(location).Binding(manual,unit)==pin);
        }
        void Tamper(int n,string name,Action<JsonNode> mutate)
        {
            Case($"F03-{n:D2}",name,()=>
            {
                RevisionFixture.Change(good,bad,mutate);
                // 使用隔离副本实际提交，旧版错误接受时不会污染其他用例。
                var dir=Directory.CreateDirectory(PathOf("损坏"+n)).FullName;
                var dbFile=Path.Combine(dir,"products.json");
                File.Copy(good,dbFile);
                File.WriteAllBytes(dbFile+".bak",backup);
                var current=ProductLibrary.Open(dir);
                Denied(()=>current.Commit(current.PreviewRestore(bad),true));
                Check(bytes.SequenceEqual(File.ReadAllBytes(dbFile)) && backup.SequenceEqual(File.ReadAllBytes(dbFile+".bak")));
                Check(ProductLibrary.Open(dir).Binding(manual,unit)==pin);
                File.Copy(bad,dbFile,true);
                var corrupt=ProductLibrary.Open(dir);
                Check(corrupt.Problem!="" && corrupt.Entries.Length==0);
                Denied(()=>corrupt.PreviewRestore(bad));
                Denied(()=>corrupt.PreviewImport(pack));
                Check(File.ReadAllBytes(dbFile).SequenceEqual(File.ReadAllBytes(bad)));
                Check(backup.SequenceEqual(File.ReadAllBytes(dbFile+".bak")));
                Protect();
            });
        }
        int i=0;
        foreach(string flag in new[]{"WriteFlag","ReadFlag","CommunicationFlag","TransmitFlag","UpdateFlag","ReadOnInitFlag"})
            Tamper(++i,flag,d=>RevisionFixture.Attribute(d,"D",flag+"=\"Enabled\"",flag+"=\"Disabled\""));
        Tamper(7,"DPT",d=>RevisionFixture.Attribute(d,"D","DPST-1-1","DPST-5-1"));
        Tamper(8,"位宽",d=>RevisionFixture.Attribute(d,"D","1 Bit","1 Byte"));
        Tamper(9,"参数约束",d=>RevisionFixture.Attribute(d,"T","maxInclusive=\"8\"","maxInclusive=\"9\""));
        static JsonNode App(JsonNode d)=>d["Programs"]![0]!;
        static JsonNode Entry(JsonNode d)=>d["Entries"]![0]!;
        static System.Text.Json.Nodes.JsonArray Fields(JsonNode d)=>App(d)["Fields"]!.AsArray();
        Tamper(10,"引用目标",d=>Fields(d).Single(f=>f!["Id"]!.ToString()=="O-1")!["Reference"]="other");
        Tamper(11,"删除字段",d=>Fields(d).RemoveAt(1));
        Tamper(12,"增加字段",d=>{var extra=Fields(d)[0]!.DeepClone();extra["Id"]="Extra";Fields(d).Add(extra);});
        Tamper(13,"应用兼容内容",d=>App(d)["Compatibility"]=new string('A',64));
        Tamper(14,"产品限制",d=>Entry(d)["Limit"]="动态模块");
        Tamper(15,"硬件声明",d=>Entry(d)["HardwareHash"]=new string('A',64));
        Tamper(16,"映射摘要",d=>Entry(d)["PairHash"]=new string('A',64));
        Tamper(17,"修改应用声明及引用",d=>{App(d)["Hash"]=new string('B',64);Entry(d)["ProgramHash"]=new string('B',64);});
        Tamper(18,"固定引用指纹不符",d=>d["Pins"]![0]!["Fingerprint"]=new string('C',64));
        Tamper(19,"条目与固定引用一起改指纹",d=>{Entry(d)["Fingerprint"]=new string('C',64);d["Pins"]![0]!["Fingerprint"]=new string('C',64);});
        Tamper(20,"应用名称",d=>Entry(d)["ProgramName"]="其他");
        Tamper(21,"字段类别",d=>Fields(d)[0]!["Kind"]="Other");
        Tamper(22,"引用原始属性",d=>RevisionFixture.Attribute(d,"O-1","RefId=\"D\"","RefId=\"E\""));
        Case("F03-23","合法恢复、重开、重复导入",()=>
        {
            var copyDb=ProductLibrary.Open(PathOf("备份副本"));
            copyDb=copyDb.Commit(copyDb.PreviewRestore(good),true);
            Check(copyDb.Binding(manual,unit)==pin && !copyDb.PreviewImport(pack).Changes);
            Protect();
        });
        Case("F03-24","合成 v1 带可核验证据迁移",()=>
        {
            var dir=Directory.CreateDirectory(PathOf("迁移库")).FullName;
            var legacy=Path.Combine(dir,"products.json");
            RevisionFixture.Change(good,legacy,d=>d.AsObject().Remove("Pins"),1);
            var old=File.ReadAllBytes(legacy);
            var m=ProductLibrary.Open(dir);
            m=m.Commit(m.PreviewBind(manual,unit,m.Entries.Single()),true,manual);
            Check(old.SequenceEqual(File.ReadAllBytes(legacy+".v1.bak")) && m.Binding(manual,unit)==pin);
        });
        Case("F03-25","迁移时字段损坏",()=>
        {
            RevisionFixture.Change(good,bad,d=>{d.AsObject().Remove("Pins");Fields(d).RemoveAt(0);},1);
            Denied(()=>ProductLibrary.Open(PathOf("待迁移")).PreviewRestore(bad));
        });
        Case("F03-26","主库损坏、合法备份和中断残留",()=>
        {
            var dir=Directory.CreateDirectory(PathOf("异常退出")).FullName;
            var f=Path.Combine(dir,"products.json");
            File.Copy(good,f+".bak"); File.WriteAllText(f,"broken");File.WriteAllText(f+".tmp","partial");
            var damaged=ProductLibrary.Open(dir);
            var restored=damaged.Commit(damaged.PreviewRestore(),true);
            Check(restored.Binding(manual,unit)==pin && bytes.SequenceEqual(File.ReadAllBytes(f+".bak")));
        });
        Case("F03-27","健康库上版恢复并保留固定版本",()=>
        {
            var m=ProductLibrary.Open(PathOf("历史"));
            m=m.Commit(m.PreviewRestore(good),true);
            RevisionFixture.Package(pack,12);
            m=m.Commit(m.PreviewImport(pack),true);
            m=m.Commit(m.PreviewRestore(),true);
            Check(m.Binding(manual,unit)==pin && m.Entries.Length==1);
        });
        Case("F03-28","相同产品键的另一合法定义不能替换健康库",()=>
        {
            var other=ProductLibrary.Open(PathOf("异库"));
            RevisionFixture.Package(pack,write:"Disabled");
            other=other.Commit(other.PreviewImport(pack),true);
            var path=PathOf("另一份.knxlib");
            other.Backup(path);
            var clean=ProductLibrary.Open(PathOf("未固定库"));
            clean=clean.Commit(clean.PreviewRestore(file+".bak"),true);
            Denied(()=>clean.PreviewRestore(path));
            Denied(()=>library.PreviewRestore(path));
            Protect();
        });
        Case("F03-29","首轮非空库缺少定义证据时停止迁移",()=>
        {
            RevisionFixture.Change(good,bad,d=>{
                d.AsObject().Remove("Pins");
                App(d).AsObject().Remove("SourceHash");
                Entry(d).AsObject().Remove("Mapping");
            },1);
            Denied(()=>ProductLibrary.Open(PathOf("缺证据")).PreviewRestore(bad));
        });
        Case("F03-30","非法备份复核失败仍可重复导入原包",()=>
        {
            RevisionFixture.Package(pack);
            Check(!library.PreviewImport(pack).Changes);
            Protect();
        });
        Console.WriteLine($"M10 第二轮专项 {passed}/{total} 未通过 {string.Join(",",failed)}");
        Check(passed==total);
    }
}
