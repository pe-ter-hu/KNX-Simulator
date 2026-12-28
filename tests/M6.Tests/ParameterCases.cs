using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Projects;

internal static partial class Program
{
    private static void VerifyParameterSample(string path,string name)
    {
        var db = ProductLibrary.Open(FilePath("样本-"+name));
        var entry = db.Entries.Single();
        if (name=="knx-pzem004t")
        {
            try { ParameterSheet.Read(db,entry,path); throw new Exception("跨应用动态引用未拒绝"); }
            catch (InvalidDataException e) when (e.Message.Contains("动态对象缺失"))
            { Console.WriteLine("M11 实包 PZEM004t 静态保留，跨应用动态引用正确拒绝"); return; }
        }
        var sheet = ParameterSheet.Read(db,entry,path);
        var expected = name switch
        {
            "bme680" => (1,10), "knx-433" => (10,5), "knx-pzem004t" => (5,9),
            "knx-sonoffS20" => (0,3), _ => (5,4)
        };
        var layout = sheet.Evaluate(System.Collections.Immutable.ImmutableDictionary<string,string>.Empty);
        Check((sheet.Parameters.Count,sheet.Objects.Count)==expected);
        Check(layout.Count(i=>i.Kind=="ParameterBlock")==1 &&
            layout.Count(i=>i.Kind=="ParameterRefRef")==expected.Item1 &&
            layout.Count(i=>i.Kind=="ComObjectRefRef")==expected.Item2);
        Check(sheet.Objects.Values.All(o=>o.Flags.Count==6 && o.Bits>0 &&
            DeviceDraft.TypeProblem(o.Dpt,o.Size,"1.001")!=null));
        if (name=="bme680") Check(sheet.Parameters.Values.Single().Default=="20");
        Console.WriteLine($"M11 实包 {name} {entry.Key} 参数 {expected.Item1} 对象 {expected.Item2}，DPT 不足，不推断关联");
    }

    private static async Task ParameterCases()
    {
        int count = 0;
        void Pass(string title) => Console.WriteLine($"M11 通过 {++count}  {title}");
        void Reject(Action act,string part)
        {
            try { act(); }
            catch (Exception e) when (e is InvalidOperationException or InvalidDataException)
            {
                Check(e.Message.Contains(part),e.Message);
                return;
            }
            throw new Exception("未拒绝 "+part);
        }

        string xml = Fixture.ParameterXml();
        string file=FilePath("参数.knxprod"), home=FilePath("参数库"), work=FilePath("参数.knxwork");
        ProductLibrary Import(string input,string folder,string path)
        {
            Fixture.Zip(path,("M-1/Hardware.xml",input));
            var db = ProductLibrary.Open(folder);
            return db.Commit(db.PreviewImport(path),true);
        }
        var library = Import(xml,home,file);
        var port = new Port();
        await using var w = new OnlineWorkspace(port,new(Transport.Usb,"usb"));
        w.Connect();
        var stream = await port.Ready;
        await WaitForRecording(w);
        w.Record(MonitorKind.Bus,true);
        w.Record(MonitorKind.Group,true);
        var editor = w.Projects.Editor;
        editor.Create("实例隔离");
        Guid Add(Kind kind,Guid parent=default,int number=1,string type="")
        {
            var n = new Node(Guid.NewGuid(),kind,kind.ToString(),parent,number,Dpt:type);
            editor.Apply(editor.Add(n),true);
            return n.Id;
        }
        var line = Add(Kind.线路,Add(Kind.区域));
        var a = Add(Kind.设备,line);
        var b = Add(Kind.设备,line,2);
        var middle = Add(Kind.中组,Add(Kind.主组));
        var g1 = Add(Kind.组地址,middle,1,"1.001");
        var g2 = Add(Kind.组地址,middle,2,"1.001");
        editor.Save(work);
        var project = editor.Current!;
        var first = project.Get(g1);
        var second = project.Get(g2);
        foreach (var id in new[]{a,b})
            library = library.Commit(library.PreviewBind(project,id,library.Entries.Single()),true,project);
        byte[] projectBytes = File.ReadAllBytes(work), catalog = File.ReadAllBytes(Path.Combine(home,"products.json"));
        var frame = Convert.FromHexString("2900BCE011010A03010081");
        stream.Deliver(Direction.RX,RawFormat.cEMI,frame,0,frame.Length);
        using var timer = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (w.Group.Count!=1 || w.Bus.Count!=1) await Task.Delay(5,timer.Token);
        var before = w.Group.Visible().Single().Interpretation;

        const string obj="APP_O-1";
        var d = DeviceDraft.Open(project,project.Get(a),library,file);
        var other = DeviceDraft.Open(project,project.Get(b),library,file);
        Check(d.Sheet.Parameters["R"] is {Original:"0",Default:"1"} && d.Value("R")=="1" &&
            d.Layout.Last().Path.Select(p=>p.Title).SequenceEqual(["设置 🌱","详细"]));
        Pass("引用覆盖、原值与页面层级");
        var edited = d.Set("S","-128");
        Check(edited.Value("S")=="-128" && other.Value("S")=="20" && d.Value("S")=="20" && d.Device!=other.Device);
        Pass("同产品双设备、取消与原始草稿隔离");
        Check(edited.Set("S","127").Set("S",null).Values.IsEmpty);
        Reject(()=>d.Set("S","128"),"范围");
        Reject(()=>d.Set("S","-129"),"范围");
        Reject(()=>d.Set("S","1.0"),"十进制");
        Pass("有符号边界、非法值和单项恢复");
        Reject(()=>d.Set("R","开"),"十进制");
        Reject(()=>d.Set("R","2"),"范围");
        Reject(()=>d.Set("T","0"),"只读");
        Reject(()=>d.Sheet.Parameters["T"].Domain.Validate("-1"),"范围");
        Check(d.Sheet.Parameters["T"].Default=="255");
        Pass("枚举原值、只读与无符号范围");
        foreach (var flag in Flags)
        {
            var value = d.Effective(obj,flag);
            Check(value is "Enabled" or "Disabled");
            var f = d.Flag(obj,flag,value!="Enabled");
            Check(f.Effective(obj,flag)!=value && f.Flag(obj,flag,null).Effective(obj,flag)==value);
        }
        Check(d.Sheet.Objects[obj].Flags["ReadFlag"] is {Definition:"Disabled",Reference:"Enabled"});
        Pass("六标志定义、引用、草稿及撤销覆盖");
        var linked = edited.Associate(obj,first,true).Associate(obj,second,true);
        Check(linked.Links.SequenceEqual([(obj,g1),(obj,g2)]) &&
            linked.Associate(obj,first,false).Links.Single()==(obj,g2));
        Reject(()=>linked.Associate(obj,first,true),"重复");
        Reject(()=>linked.Associate(obj,first with {Name="外部"},false),"当前工程");
        Pass("有序多关联、解除、重复及外部引用拒绝");
        var off = linked.Set("R","0");
        Check(off.Layout.Last().Id=="C" && off.Links.Length==2 && off.Change.Contains("保留失效关联") &&
            off.Problem(obj,first)!=null && off.Associate(obj,first,false).Links.Length==1);
        Reject(()=>off.Set("S","10"),"隐藏");
        Reject(()=>off.Flag(obj,"ReadFlag",true),"关闭");
        Pass("关闭保留失效关联、默认分支与隐藏编辑保护");
        Check(off.Set("R","1").Value("S")=="-128" && off.ResetValues().Value("S")=="20" &&
            off.ResetValues().Change.Contains("需复核"));
        Check(linked.Flag(obj,"CommunicationFlag",false).Change.Contains("保留失效关联"));
        Pass("恢复显隐、批量预览与通信关闭影响");
        Check(DeviceDraft.TypeProblem("DPST-5-1","1 Byte","5.001")==null);
        foreach (var (raw,size) in new[]{("DPST-5-10","1 Byte"),("DPST-5-1","2 Bytes"),("DPST-5-1","4 Bits"),
            ("DPT-5","1 Byte"),("","1 Byte"),("DPST-5-1 DPST-5-10","1 Byte"),("DPST-5-1","0 Bit"),
            ("DPST-5-1","bad"),("DPST-9-1","2 Bytes")})
            Check(DeviceDraft.TypeProblem(raw,size,"5.001")!=null);
        Pass("P1-06 位宽、同宽异义、主类型、缺失、多候选与未知");
        d.Verify(editor.Current,library);
        Reject(()=>d.Verify(project,ProductLibrary.Open(home)),"变化");
        Reject(()=>d.Verify(Manual(FilePath("外部.knxwork")).Current,library),"变化");
        Check(!editor.Dirty && editor.Current==project && File.ReadAllBytes(work).SequenceEqual(projectBytes) &&
            File.ReadAllBytes(Path.Combine(home,"products.json")).SequenceEqual(catalog));
        Pass("跨工程与过期库快照拒绝、取消零落盘");
        Check(before==w.Group.Visible().Single().Interpretation && before==w.Bus.Visible().Single().Interpretation &&
            w.Tx==0 && port.Sends==0 && w.Dropped==0);
        Pass("模拟在线双页历史保持，草稿零发送");
        editor.Apply(editor.Info("改名",""),true);
        Reject(()=>d.Verify(editor.Current,library),"变化");
        Pass("工程修订后原草稿失效");
        void Malformed(string from,string to,string error)
        {
            string path = FilePath("异常参数.knxprod");
            var db = Import(xml.Replace(from,to),FilePath(Guid.NewGuid().ToString()),path);
            Reject(()=>ParameterSheet.Read(db,db.Entries.Single(),path).Evaluate(d.Values),error);
            Pass(error);
        }
        Malformed("ParamRefId=\"R\"","ParamRefId=\"S\"","循环依赖");
        Malformed("ParamRefId=\"R\"","ParamRefId=\"X\"","缺少条件参数");
        Malformed("test=\"1\"","test=\"run()\"","十进制");
        Malformed("<when default=\"true\">","<when test=\"1\">","条件重复");
        Malformed("<Dynamic>","<Dynamic><未知/>","未支持动态结构");
        Malformed("<Dynamic>","<Dynamic><Script/>","脚本");
        Malformed("maxInclusive=\"127\"","maxInclusive=\"128\"","位宽不符");
        Malformed("RefId=\"N\"","RefId=\"K\"","重复指向");
        Malformed("<ParameterRefRef RefId=\"R\"/>","","条件依赖的参数未展示");
        string textPath=FilePath("文本.knxprod");
        var textXml=xml.Replace("""<TypeNumber Type="signedInt" SizeInBit="8" minInclusive="-128" maxInclusive="127"/>""",
            """<TypeText SizeInBit="32"/>""");
        var texts=Import(textXml,FilePath("文本库"),textPath);
        var domain=ParameterSheet.Read(texts,texts.Entries.Single(),textPath).Parameters["S"].Domain;
        domain.Validate(" a b"); domain.Validate("");
        Reject(()=>domain.Validate("abcde"),"ASCII");
        Reject(()=>domain.Validate("温度"),"ASCII");
        Pass("定长文本边界，未知多字节编码拒绝");
        var lockedPath=FilePath("锁定.knxprod");
        var lockXml=xml.Replace("""RefId="D" ReadFlag="Enabled" """.TrimEnd(),
            """RefId="D" ReadFlag="Enabled" ReadFlagLocked="true" """.TrimEnd()).Replace("""ReadOnInitFlag="Disabled" """.TrimEnd(),"");
        var lockedDb=Import(lockXml,FilePath("锁定库"),lockedPath);
        var lockedSheet=ParameterSheet.Read(lockedDb,lockedDb.Entries.Single(),lockedPath);
        Check(lockedSheet.Objects[obj].Flags["ReadFlag"].Locked &&
            lockedSheet.Objects[obj].Flags["ReadOnInitFlag"].InheritedValue==null);
        Pass("锁定标志及未声明状态保留");
        Fixture.Zip(file,("M-1/Hardware.xml",xml.Replace("温度","温差")));
        Reject(()=>ParameterSheet.Read(library,library.Entries.Single(),file),"原包");
        Pass("同身份替换原包拒绝");
        ConfigurationCases(Pass);
    }
}
