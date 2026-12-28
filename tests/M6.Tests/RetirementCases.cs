using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static void RetirementCases()
    {
        var pack=FilePath("退役.knxprod");
        RevisionFixture.Package(pack);
        int total=0,passed=0;
        void Case(int n,string name,Action<OriginCase,Node> run,bool pin=true)
        {
            var id=$"M10-F01-A-R{n:D2}";
            total++;
            try
            {
                var c=new OriginCase(FilePath(id),pack,"");
                var a=c.ManualDevice();
                if(pin) Check(c.Bind(a.Id));
                var original=c.Library.Pins;
                var backup=c.PathOf("正常.knxlib");
                c.Library.Backup(backup);
                var main=c.PathOf("products.json");
                var paths=new[]{pack,main,main+".bak",backup}.Where(File.Exists).ToDictionary(x=>x,File.ReadAllBytes);
                Check(!pin || paths.Count==4);
                try { run(c,a); }
                finally
                {
                    Check(paths.All(x=>File.ReadAllBytes(x.Key).SequenceEqual(x.Value)));
                    Check(c.Library.Pins.SequenceEqual(original));
                }
                passed++;
                Console.WriteLine($"{id} 通过 {name}");
            }
            catch(Exception ex) { Console.WriteLine($"{id} 未通过 {name} {ex.Message}"); }
        }
        static string ListFile(OriginCase c)=>c.Receipt+".retired";
        static void Occupy(string path,Action action)
        {
            var saved=path+".test-copy";
            bool existed=File.Exists(path);
            if(existed) File.Move(path,saved);
            Directory.CreateDirectory(path);
            try { action(); }
            finally
            {
                Directory.Delete(path);
                if(existed) File.Move(saved,path);
            }
        }
        static void DeleteSave(OriginCase c,Node a)
        {
            c.Delete(a.Id);
            c.Save();
            Check(!c.Editor.Dirty && !ProjectStore.Read(c.Work).Data.Nodes.Any(n=>n.Id==a.Id));
        }
        static void Fail(OriginCase c,Node a)=>Occupy(ListFile(c),()=>DeleteSave(c,a));

        // 实际第三轮/第四轮库调用路径。若复用成功，继续保存重开并读取固定引用和绑定资格。
        static void Probe(OriginCase c,Node a)
        {
            c.Reopen();
            bool reused=c.TryReuse(a);
            c.Save();
            c.Reopen();
            var saved=ProjectStore.Read(c.Work);
            bool present=saved.Data.Nodes.Any(x=>x.Id==a.Id);
            var inherited=present ? c.Library.Binding(c.Project,a.Id) : null;
            bool eligible=present && c.Eligible(a.Id);
            Console.WriteLine($"退役核查 复用={reused} 落盘={present} 继承={inherited?.Key.ToString()??"无"} 资格={eligible} 登记={c.Library.Pins.Length}");
            Check(!reused && !present && inherited==null && !eligible && !c.TryReuse(a));
        }
        static void Prior(OriginCase c,Node a)
        {
            var b=c.Add(a.Parent,2);
            c.Save(); c.Delete(b); c.Save();
            Check(File.Exists(ListFile(c)));
        }

        Case(1,"正常退役、固定引用仍在", (c,a)=>{ DeleteSave(c,a); Probe(c,a); });
        Case(2,"00 原复现，首次退役写入受阻，解除占用后重开",(c,a)=>
        {
            Check(!File.Exists(ListFile(c)));
            Fail(c,a);
            Check(!File.Exists(ListFile(c)));
            Probe(c,a);
        });
        Case(3,"已有退役清单更新受阻，旧文件仍在",(c,a)=>
        {
            Prior(c,a);
            var bytes=File.ReadAllBytes(ListFile(c));
            Fail(c,a);
            Check(bytes.SequenceEqual(File.ReadAllBytes(ListFile(c))));
            Probe(c,a);
        });
        Case(4,"单独回放缺少 A 的旧清单",(c,a)=>
        {
            Prior(c,a);
            var bytes=File.ReadAllBytes(ListFile(c));
            DeleteSave(c,a);
            File.WriteAllBytes(ListFile(c),bytes);
            Probe(c,a);
        });
        Case(5,"退役清单截断",(c,a)=>
        {
            DeleteSave(c,a);
            File.WriteAllText(ListFile(c),"{");
            Probe(c,a);
        });
        Case(6,"有效主凭据要求的退役文件丢失",(c,a)=>
        {
            DeleteSave(c,a);
            File.Delete(ListFile(c));
            Probe(c,a);
        });
        Case(7,"退役成功而主凭据被占用",(c,a)=>
        {
            Occupy(c.Receipt,()=>DeleteSave(c,a));
            Check(File.Exists(ListFile(c)));
            Probe(c,a);
        });
        Case(8,"未固定设备也保护其历史",(c,a)=>{ Fail(c,a); Probe(c,a); },false);
        Case(9,"原会话重试、允许全新设备且无旧引用",(c,a)=>
        {
            Fail(c,a);
            Check(!c.TryReuse(a));
            c.Save(); c.Reopen();
            Check(!c.TryReuse(a));
            var b=c.Add(a.Parent,a.Number);
            c.Save(); c.Reopen();
            Check(c.Eligible(b) && c.Library.Binding(c.Project,b)==null);
        });
        Case(10,"故障后连续保存不把缺失历史认证为空",(c,a)=>
        {
            Fail(c,a); c.Reopen(); c.Save(); c.Rename(1); c.Save(); c.Save();
            Probe(c,a);
        });
        Case(11,"故障后原会话撤销，恢复 A 及原固定引用",(c,a)=>
        {
            var pin=c.Library.Pins.Single();
            Fail(c,a); c.Undo(); c.Save(); c.Reopen();
            Check(c.Project.Get(a.Id)==a && c.Library.Binding(c.Project,a.Id)==pin && c.Eligible(a.Id));
        });
        Case(12,"故障后从原工程备份恢复为独立副本",(c,a)=>
        {
            var id=c.Project.Data.Id;
            Fail(c,a); c.Reopen(); c.Recover();
            Check(c.Project.Data.Id!=id && c.Project.Get(a.Id)==a && c.Eligible(a.Id));
            Check(c.Library.Binding(c.Project,a.Id)==null && c.Library.Pins.Single().Project==id);
        });
        Case(13,"退役历史完整的另存副本不继承原固定引用",(c,a)=>
        {
            string copy=c.PathOf("另存.knxwork");
            c.Editor.Save(copy); c.Editor.Open(copy);
            Check(c.Eligible(a.Id) && c.Library.Binding(c.Project,a.Id)==null);
            DeleteCopy();
            void DeleteCopy()
            {
                c.Delete(a.Id); c.Save(); c.Reopen();
                Check(c.Library.Binding(c.Project,a.Id)==c.Library.Pins.Single());
            }
        });
        Case(14,"从未发生退役时正常新增",(c,a)=>
        {
            c.Reopen();
            Check(!File.Exists(ListFile(c)));
            var b=c.Add(a.Parent,2);
            c.Save(); c.Reopen();
            Check(c.Eligible(a.Id) && c.Eligible(b) && c.Library.Binding(c.Project,b)==null);
        });
        Case(15,"正常退役后撤销，空清单可重开、可继续新增",(c,a)=>
        {
            DeleteSave(c,a); c.Undo(); c.Save(); c.Reopen();
            var b=c.Add(a.Parent,2);
            c.Save(); c.Reopen();
            Check(c.Eligible(a.Id) && c.Eligible(b) && c.Library.Binding(c.Project,a.Id)==c.Library.Pins.Single());
        });
        Case(16,"主凭据和退役清单同时不可用",(c,a)=>
        {
            Occupy(c.Receipt,()=>Fail(c,a));
            File.Delete(c.Receipt);
            Probe(c,a);
        });
        Case(17,"直接构造无当前证据的查询快照，不返回旧引用",(c,a)=>
        {
            Fail(c,a); c.Reopen();
            var data=c.Project.Data;
            var other=new CheckedProject(data with { Nodes=data.Nodes.Add(new Node(a.Id,Kind.设备,"新实例",a.Parent,a.Number)) });
            ProductPin? pin=null;
            try { pin=c.Library.Binding(other,a.Id); }
            catch(InvalidOperationException e) when(e.Message.Contains("来源")) { }
            var lib=c.Library;
            try { lib.PreviewBind(other,a.Id,lib.Entries.Single()); throw new Exception("无证据预览成功"); }
            catch(InvalidDataException e) when(e.Message.Contains("设备缺少")) { }
            Check(pin==null);
        });
        Case(18,"预览后退役清单损坏不能提交",(c,a)=>
        {
            Prior(c,a);
            var project=c.Project;
            var lib=c.Library;
            var draft=lib.PreviewBind(project,a.Id,lib.Entries.Single());
            File.WriteAllText(ListFile(c),"broken");
            try { lib.Commit(draft,true,project); throw new Exception("仍允许提交"); }
            catch(InvalidOperationException e) when(e.Message.Contains("来源")) { }
            Check(c.Library.Pins.IsEmpty && !c.Eligible(a.Id));
        },false);
        Case(19,"正常退役后新设备使用原地址，不继承固定引用",(c,a)=>
        {
            DeleteSave(c,a); c.Reopen();
            var b=c.Add(a.Parent,a.Number);
            c.Save(); c.Reopen();
            Check(!c.TryReuse(a) && c.Library.Binding(c.Project,b)==null && c.Eligible(b));
        });
        Case(20,"故障解除后恢复完整同版清单再重开",(c,a)=>
        {
            Prior(c,a);
            var list=ListFile(c);
            var bytes=File.ReadAllBytes(list);
            File.Delete(list);
            c.Reopen();
            Check(!c.Eligible(a.Id));
            File.WriteAllBytes(list,bytes);
            c.Reopen();
            Check(c.Eligible(a.Id) && c.Library.Binding(c.Project,a.Id)==c.Library.Pins.Single());
        });
        Console.WriteLine($"M10 第四轮退役专项 {passed}/{total}");
        Check(passed==total);
    }
}
