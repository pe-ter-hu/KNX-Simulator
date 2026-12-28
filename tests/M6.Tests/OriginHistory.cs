using System.Text.Json;
using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static void OriginHistory()
    {
        int total=0,passed=0;
        var pack=FilePath("撤销.knxprod");
        var source=FilePath("无来源.knxproj");
        RevisionFixture.Package(pack);
        RevisionFixture.Unlinked(source);
        void Case(string number,string label,Action<OriginCase> run)
        {
            total++;
            try
            {
                var c=new OriginCase(FilePath(number),pack,source);
                run(c);
                passed++;
                Console.WriteLine($"M10-F01-{number} 通过 {label}");
            }
            catch(Exception ex) { Console.WriteLine($"M10-F01-{number} 未通过 {label} {ex.Message}"); }
        }

        void Reuse(OriginCase c,bool save)
        {
            var a=c.Import();
            Check(!c.Eligible(a.Id));
            c.Delete(a.Id);
            if(save) c.Save();
            bool reused=c.TryReuse(a);
            // 若禁止复用，则以新 ID 继续覆盖相同的两次撤销。
            if(!reused) c.Add(a.Parent,a.Number);
            if(save) c.Save();
            c.Undo();
            if(save) c.Save();
            c.Undo();
            Check(c.Project.Get(a.Id)==a);
            c.Save();
            bool before=c.Eligible(a.Id);
            c.Reopen();
            bool after=c.Eligible(a.Id);
            bool bound=c.Bind(a.Id);
            Console.WriteLine($"来源 A 复用={reused} 重开前={before} 重开后={after} 提交={bound} {c.Pins()}");
            Check(!before && !after && !bound && c.Pins().Length==0);
        }
        Case("A01","原导入身份与双撤销",c=>Reuse(c,false));
        Case("A02","删除、新增、两次撤销分别保存",c=>Reuse(c,true));
        Case("A03","撤销新增后保存空集合",c=>
        {
            var a=c.ManualDevice();
            c.Undo(); c.Save(); c.Reopen();
            Check(!c.HasReceipt(a.Id) && !c.Project.Data.Nodes.Any(n=>n.Id==a.Id));
        });
        Case("A04","删除最后一台后清空，撤销后重新登记",c=>
        {
            var a=c.ManualDevice();
            c.Delete(a.Id); c.Save(); c.Save();
            Check(!c.HasReceipt(a.Id));
            c.Undo(); c.Save(); c.Reopen();
            Check(c.Bind(a.Id));
        });
        Case("A05","历史淘汰后不得复用已删除的导入身份",c=>
        {
            var a=c.Import();
            c.Delete(a.Id);
            for(int i=0;i<35;i++) c.Rename(i);
            Check(!c.TryReuse(a));
            for(int i=0;i<32;i++) c.Undo();
            try { c.Editor.Undo(); throw new Exception("超过历史上限"); }
            catch(InvalidOperationException e) when(e.Message.Contains("没有可撤销")) { }
            c.Save(); c.Reopen();
            Check(!c.TryReuse(a));
        });
        Case("A06","同一 GUID 只在另一个工程合法手建",c=>
        {
            var a=c.Import();
            var other=new ProjectSession().Editor;
            other.Create("另一个工程");
            Guid area=Guid.NewGuid(),line=Guid.NewGuid();
            foreach(var n in new[]{new Node(area,Kind.区域,"区域",default,1),new Node(line,Kind.线路,"线",area,1),
                    new Node(a.Id,Kind.设备,"同 ID",line,1)})
                other.Apply(other.Add(n),true);
            other.Save(c.PathOf("另一工程.knxwork"));
            Check(c.Bind(a.Id,other.Current!) && !c.Bind(a.Id) && c.Library.Pins.Length==1);
        });
        Case("A07","删除已固定设备后重开禁止另一设备继承其 ID",c=>
        {
            var a=c.ManualDevice();
            Check(c.Bind(a.Id));
            c.Delete(a.Id); c.Save(); c.Rename(1); c.Save(); c.Reopen();
            Check(!c.TryReuse(a));
            var b=c.Add(a.Parent,a.Number);
            c.Save(); c.Reopen();
            Check(c.Library.Binding(c.Project,b)==null && c.Library.Pins.Single().Device==a.Id);
        });
        Case("A08","取消新增或撤销不发布来源变更",c=>
        {
            var a=c.Import();
            var b=new Node(Guid.NewGuid(),Kind.设备,"新增",a.Parent,3);
            c.Editor.Apply(c.Editor.Add(b),false);
            c.Apply(c.Editor.Add(b));
            c.Editor.Apply(c.Editor.Undo(),false);
            c.Save(); c.Reopen();
            Check(!c.Bind(a.Id) && c.Bind(b.Id));
        });
        Case("A09","混合来源另存与恢复均不推断导入资格",c=>
        {
            var a=c.Import();
            var b=c.Add(a.Parent,3);
            c.Save(); c.Rename(1); c.Save();
            c.Editor.Save(c.PathOf("另存.knxwork"));
            Check(!c.Bind(a.Id) && c.Bind(b));
            c.Recover();
            Check(!c.Bind(a.Id) && c.Bind(b) && c.Library.Pins.Length==2);
        });
        Case("B01","手建 A、增 B 删 A、保存撤销再保存",c=>
        {
            var a=c.ManualDevice();
            Check(c.Eligible(a.Id));
            var b=c.Add(a.Parent,2);
            c.Delete(a.Id); c.Save();
            Check(c.Eligible(b));
            c.Undo(); c.Save();
            bool before=c.Eligible(a.Id);
            c.Reopen();
            bool after=c.Eligible(a.Id);
            bool bound=c.Bind(a.Id),other=c.Bind(b);
            Console.WriteLine($"来源 B 重开前A={before} 重开后A={after} 提交A={bound} 提交B={other} {c.Pins()}");
            Check(before && after && bound && other && c.Library.Pins.Length==2);
        });
        Case("B02","连续撤销删除和新增，保留既有固定引用",c=>
        {
            var a=c.ManualDevice();
            Check(c.Bind(a.Id));
            var pin=c.Library.Pins.Single();
            var b=c.Add(a.Parent,2);
            c.Delete(a.Id); c.Save();
            c.Undo(); c.Save(); c.Undo(); c.Save(); c.Save(); c.Reopen();
            Check(c.Eligible(a.Id) && !c.HasReceipt(b) && c.Library.Binding(c.Project,a.Id)==pin);
        });
        Case("B03","另存只继承撤销后的当前集合",c=>
        {
            var a=c.ManualDevice();
            var b=c.Add(a.Parent,2);
            c.Save(); c.Undo();
            c.Editor.Save(c.PathOf("另存.knxwork"));
            Check(c.Bind(a.Id) && !c.HasReceipt(b));
            c.Reopen();
            Check(c.Bind(a.Id) && c.Bind(b));
        });
        Case("B04","恢复备份按上版来源，当前已删除的设备仍能在副本绑定",c=>
        {
            var a=c.ManualDevice();
            var b=c.Add(a.Parent,2);
            c.Delete(a.Id); c.Save(); c.Save();
            c.Rename(1); c.Undo(); c.Save();
            c.Recover();
            Check(c.Bind(a.Id) && !c.HasReceipt(b));
        });
        Case("B05","改址、移动线路、改型号及清空备注",c=>
        {
            var a=c.ManualDevice();
            var line=new Node(Guid.NewGuid(),Kind.线路,"第二线路",c.Project.Get(a.Parent).Parent,2);
            c.Apply(c.Editor.Add(line));
            c.Apply(c.Editor.Edit(c.Project.Get(a.Id) with {Parent=line.Id,Number=7,Model="P"}));
            c.Apply(c.Editor.Info("改名",""));
            c.Save(); c.Reopen();
            Check(c.Project.Get(a.Id).Number==7 && c.Bind(a.Id));
        });
        Case("B06","工程保存失败不改凭据，重试成功后生效",c=>
        {
            var a=c.ManualDevice();
            var old=File.ReadAllBytes(c.Receipt);
            var b=c.Add(a.Parent,2);
            using(File.Create(c.Work+".lock"))
            {
                try { c.Save(); throw new Exception("未拒绝被锁工程"); }
                catch(IOException) { }
            }
            File.Delete(c.Work+".lock");
            Check(c.Editor.Dirty && old.SequenceEqual(File.ReadAllBytes(c.Receipt)) && !c.Eligible(b));
            c.Save(); c.Reopen();
            Check(c.Bind(a.Id) && c.Bind(b));
        });
        Case("B07","凭据损坏后保守拒绝，不能由改名重建",c=>
        {
            var a=c.ManualDevice();
            File.WriteAllText(c.Receipt,"{");
            c.Reopen(); c.Rename(2); c.Save(); c.Reopen();
            Check(!c.Bind(a.Id));
        });
        Case("B08","凭据目标不可写不影响工程成功保存，原会话可重试",c=>
        {
            var a=c.ManualDevice();
            File.Delete(c.Receipt);
            Directory.CreateDirectory(c.Receipt);
            try
            {
                var b=c.Add(a.Parent,2);
                c.Save();
                Check(!c.Editor.Dirty && ProjectStore.Read(c.Work).Data.Nodes.Any(x=>x.Id==b) && !c.Bind(b));
            }
            finally { Directory.Delete(c.Receipt); }
            c.Save(); c.Reopen();
            Check(c.Bind(a.Id) && c.Bind(c.Project.Data.Nodes.Single(n=>n.Kind==Kind.设备 && n.Number==2).Id));
        });
        Case("B09","旧快照凭据不能用于不同工程修订",c=>
        {
            var a=c.ManualDevice();
            var old=File.ReadAllBytes(c.Receipt);
            c.Rename(3); c.Save();
            File.WriteAllBytes(c.Receipt,old);
            c.Reopen();
            Check(!c.Bind(a.Id));
        });
        Case("B10","有效历史上限内撤销恢复并重开",c=>
        {
            var a=c.ManualDevice();
            var b=c.Add(a.Parent,2);
            c.Delete(a.Id); c.Save();
            for(int i=0;i<31;i++) c.Rename(i);
            for(int i=0;i<32;i++) c.Undo();
            c.Save(); c.Reopen();
            Check(c.Bind(a.Id) && c.Bind(b));
        });
        Console.WriteLine($"M10 第三轮来源专项 {passed}/{total}");
        Check(passed==total);
    }

    private sealed class OriginCase
    {
        public ProjectEditor Editor {get;private set;}=new ProjectSession().Editor;
        public CheckedProject Project=>Editor.Current!;
        public string Work=>PathOf("测试.knxwork");
        private readonly string _home,_source;
        public ProductLibrary Library=>ProductLibrary.Open(_home);
        public string PathOf(string name)=>Path.Combine(_home,name);
        public string Receipt=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KNX-Simulator","Products","Origins",Project.Data.Id.ToString("N")+".json");

        public OriginCase(string home,string package,string source)
        {
            _home=home;
            _source=source;
            var lib=Library;
            lib.Commit(lib.PreviewImport(package),true);
        }

        public bool HasReceipt(Guid id)=>File.Exists(Receipt) &&
            JsonSerializer.Deserialize<Guid[]>(JsonDocument.Parse(File.ReadAllBytes(Receipt)).RootElement.GetProperty("Devices"))!.Contains(id);
        public Node Import()
        {
            Editor.ApplyImport(Editor.PreviewImport(_source),Work,true);
            Check(Project.Data.Links.IsEmpty);
            return Project.Data.Nodes.First(n=>n.Kind==Kind.设备);
        }
        public Node ManualDevice()
        {
            Editor=Manual(Work);
            return Project.Data.Nodes.Single(n=>n.Kind==Kind.设备);
        }
        public void Apply(ProjectDraft draft)=>Editor.Apply(draft,true);
        public void Delete(Guid id)=>Apply(Editor.Delete(Project.Get(id)));
        public void Save()=>Editor.Save();
        public void Rename(int n)=>Apply(Editor.Info("编辑"+n,""));
        public void Undo()=>Apply(Editor.Undo());
        public void Reopen()
        {
            Editor=new ProjectSession().Editor;
            Editor.Open(Work);
        }
        public void Recover()
        {
            Editor.Open(Work+".bak",recover:true);
            string path=PathOf("恢复.knxwork");
            Editor.Save(path); Editor.Open(path);
        }
        public Guid Add(Guid line,int number)
        {
            var n=new Node(Guid.NewGuid(),Kind.设备,"设备B",line,number);
            Apply(Editor.Add(n));
            return n.Id;
        }
        public bool TryReuse(Node a)
        {
            try { Apply(Editor.Add(new Node(a.Id,Kind.设备,"复用",a.Parent,a.Number))); return true; }
            catch(InvalidOperationException e) when(e.Message.Contains("标识")) { return false; }
        }
        public bool Eligible(Guid id)=>Test(id,Project,false);
        public bool Bind(Guid id,CheckedProject? project=null)=>Test(id,project??Project,true);
        private bool Test(Guid id,CheckedProject project,bool confirm)
        {
            var lib=Library;
            ProductChange draft;
            try { draft=lib.PreviewBind(project,id,lib.Entries.Single()); }
            catch(InvalidDataException e) when(e.Message.Contains("设备缺少")) { return false; }
            if(confirm)
            {
                lib.Commit(draft,true,project);
                Check(Library.Binding(project,id)?.Key is {Maker:"M-1",Hardware:"H",Product:"P",Assignment:"HPA9",Application:"A9",Version:9});
            }
            return true;
        }
        public string Pins()=>string.Join(" ",Library.Pins.Select(p=>$"{p.Device:N}→{p.Key.Application} v{p.Key.Version}"));
    }
}
