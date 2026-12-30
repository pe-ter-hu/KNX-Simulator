using Knx.Application;
using Knx.Core.Contracts;
using Knx.Offline;
using Knx.Projects;
using static Knx.Application.ProgramStage;
using static Knx.Application.ProgramScope;
using static Knx.Application.ProgramTrial;

internal static partial class Program
{
    // 与 M11 参数夹具共用内容。固定时间和换行，便于手工复核同一原包，只允许新文件。
    private static void ProgrammingSample(string output)
    {
        if (!string.Equals(Path.GetExtension(output),".knxprod",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请指定新建的 .knxprod 文件名。");
        using var bytes=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(bytes,System.IO.Compression.ZipArchiveMode.Create,true))
        {
            var entry=zip.CreateEntry("M-1/Hardware.xml",System.IO.Compression.CompressionLevel.NoCompression);
            entry.LastWriteTime=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
            using var xml=entry.Open();
            xml.Write(System.Text.Encoding.UTF8.GetBytes(Fixture.ParameterXml().ReplaceLineEndings("\n")));
        }
        using var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        bytes.WriteTo(file);
        Console.WriteLine("M13 合成样本 M-1 / K / APP v9，仅用于隔离演练。");
    }

    private static void VerifyProgrammingSample(string package,string name)
    {
        string root=FilePath("编程核对-"+name);
        var workspace=new OfflineWorkspace(new SampleSource());
        var editor=workspace.Projects.Editor;
        editor.Create("样本预检");
        Guid Add(Kind kind,Guid parent=default)
        {
            var node=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,1);
            editor.Apply(editor.Add(node),true);
            return node.Id;
        }
        var device=Add(Kind.设备,Add(Kind.线路,Add(Kind.区域)));
        string path=FilePath(name+"-预检.knxwork");
        editor.Save(path);
        var before=File.ReadAllBytes(path);
        var db=ProductLibrary.Open(root);
        db=db.Commit(db.PreviewImport(package),true);
        db=db.Commit(db.PreviewBind(editor.Current!,device,db.Entries.Single()),true,editor.Current);
        using var queue=new ProgrammingQueue(workspace,root,root,()=>true);
        string reason=name=="knx-pzem004t" ? "动态对象缺失" : "DPT 缺失";
        try
        {
            queue.Preview(device,package,[queue.Fixture(device)],ProgramScope.完整);
            throw new Exception("公开样本不应通过设备编程预检。");
        }
        catch(InvalidDataException ex) when (ex.Message.Contains(reason))
        {
            Check(workspace.Tx==0 && queue.Count==0 && !editor.Dirty && File.ReadAllBytes(path).SequenceEqual(before));
            Console.WriteLine($"M13 公开样本 {name} 预检拒绝 · {ex.Message}");
        }
    }

    private static async Task ProgrammingCases()
    {
        int count=0;
        void Pass(string name)=>Console.WriteLine($"M13 通过 {++count:D2}  {name}");
        void Reject(Action action,string message)
        {
            try { action(); }
            catch(Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                Check(ex.Message.Contains(message),ex.Message);
                return;
            }
            throw new Exception("未拒绝 "+message);
        }
        string file=FilePath("编程.knxwork"),package=FilePath("编程.knxprod"),folder=FilePath("编程产品");
        var workspace=new OfflineWorkspace(new SampleSource());
        var editor=workspace.Projects.Editor;
        editor.Create("模拟隔离线");
        Guid Add(Kind kind,Guid parent=default,int number=1,string dpt="")
        {
            var node=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,number,Dpt:dpt);
            editor.Apply(editor.Add(node),true);
            return node.Id;
        }
        var line=Add(Kind.线路,Add(Kind.区域));
        var a=Add(Kind.设备,line);
        var b=Add(Kind.设备,line,2);
        var group=Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),1,"1.001");
        editor.Save(file);
        ProgrammingSample(package);
        var sample=File.ReadAllBytes(package);
        Reject(()=>ProgrammingSample(package),"");
        Reject(()=>ProgrammingSample(file),"knxprod");
        Check(File.ReadAllBytes(package).SequenceEqual(sample));
        var db=ProductLibrary.Open(folder);
        db=db.Commit(db.PreviewImport(package),true);
        CheckedProject P()=>editor.Current!;
        string Home()=>FilePath(Guid.NewGuid().ToString("N"));
        string root=Home();
        bool allowed=true;
        var clock=new LabTime();
        ProgrammingQueue Start(string? path=null)=>new(workspace,folder,path??root,()=>allowed,clock);
        using var q=Start();
        Reject(()=>q.Fixture(a),"固定产品");
        Pass("无固定引用拒绝");
        foreach (var id in new[]{a,b})
            db=db.Commit(db.PreviewBind(P(),id,db.Entries.Single()),true,P());
        DeviceDraft Draft()=>DeviceDraft.Open(P(),P().Get(a),db,package);
        void Configure(DeviceDraft draft)
        {
            editor.Apply(editor.Configure(draft),true);
            editor.Save(confirmUpgrade:true);
        }
        const string obj="APP_O-1";
        Configure(Draft().Set("S","42").Associate(obj,P().Get(group),true));
        var target=q.Fixture(a);
        ProgrammingPlan Plan(ProgrammingQueue queue,ProgramScope scope=完整,ProgramTrial trial=正常,Guid? id=null) =>
            queue.Preview(id??a,package,[queue.Fixture(id??a)],scope,trial);
        void InvalidTarget(string reason,params ProgramTarget[] input)
        {
            Reject(()=>q.Preview(a,package,input,完整),"目标");
            Pass(reason);
        }
        InvalidTarget("无应答");
        InvalidTarget("同址多设备",target,target);
        InvalidTarget("空身份",target with { Identity="" });
        InvalidTarget("错身份同址",target with { Identity="SIM-OTHER" });
        InvalidTarget("错物理地址",target with { Address="1.1.2" });
        InvalidTarget("错误设备标识",target with { Device=b });
        InvalidTarget("错误工程",target with { Project=Guid.NewGuid() });
        InvalidTarget("厂家不符",target with { Product=target.Product with { Maker="M-2" } });
        InvalidTarget("型号不符",target with { Product=target.Product with { Product="P2" } });
        InvalidTarget("硬件版本不符",target with { Product=target.Product with { HardwareVersion="3" } });
        InvalidTarget("应用不符",target with { Product=target.Product with { Application="OTHER" } });
        InvalidTarget("应用版本不符",target with { Product=target.Product with { Version=10 } });
        InvalidTarget("固定指纹不符",target with { Fingerprint="" });
        Reject(()=>Plan(q,仅参数),"基线");
        Reject(()=>Plan(q,仅对象与关联),"基线");
        Pass("缺少完整基线禁止部分计划");
        var p=Plan(q);
        Check(p.Preview.Contains("参数 S / L = 42") && p.Preview.Contains("1/1/1") &&
            p.Preview.Contains("APP v9") && p.Preview.Contains("角色未核实") && p.Preview.Contains(target.Fingerprint));
        Pass("应用参数对象关联与风险预览");
        Reject(()=>q.Authorize(p,false),"确认");
        Reject(()=>q.Authorize(p,true),"已使用");
        Check(q.Count==0);
        Pass("拒绝确认、撤销许可");
        p=Plan(q);
        clock.Now+=60000;
        Reject(()=>q.Authorize(p,true),"过期");
        Pass("预览有效期边界");
        p=Plan(q);
        using var other=Start();
        Reject(()=>other.Authorize(p,true),"跨窗口");
        q.Authorize(p,true);
        Reject(()=>q.Authorize(p,true),"已使用");
        Reject(()=>q.Authorize(Plan(q),true),"重复目标");
        Check(q.CancelWaiting() is [{Stage:取消}] && q.Count==0);
        Pass("许可归属、单次消费、同目标互斥和等待项撤销");
        p=Plan(q);
        editor.Open(file);
        Reject(()=>q.Authorize(p,true),"变化");
        Pass("同工程重开旧预览失效");
        p=Plan(q);
        editor.Apply(editor.Info(P().Data.Name,"修订"),true);
        Reject(()=>q.Authorize(p,true),"变化");
        editor.Open(file,true);
        Pass("工程修订变化拒绝");
        p=Plan(q);
        string catalog=Path.Combine(folder,"products.json");
        byte[] products=File.ReadAllBytes(catalog);
        File.Delete(catalog);
        Reject(()=>q.Authorize(p,true),"");
        File.WriteAllBytes(catalog,products);
        Pass("固定产品库丢失");
        p=Plan(q);
        byte[] source=File.ReadAllBytes(package);
        File.AppendAllText(package,"x");
        Reject(()=>q.Authorize(p,true),"原包");
        File.WriteAllBytes(package,source);
        Pass("原包替换拒绝");
        p=Plan(q);
        allowed=false;
        Reject(()=>q.Authorize(p,true),"会话");
        allowed=true;
        Pass("切换接口禁用");
        p=Plan(q);
        workspace.Open(Mode.BusMonitor,false,true);
        Reject(()=>Plan(q),"独占");
        workspace.End();
        Reject(()=>q.Authorize(p,true),"会话");
        Pass("独占拒绝、切回后旧会话不能复用");
        q.Authorize(Plan(q),true);
        clock.Now+=60000;
        Check(await q.RunNextAsync() is {Stage:失败,Pending:false});
        Pass("等待期间许可过期");
        byte[] original=File.ReadAllBytes(file);
        var stages=new List<ProgramStage>();
        q.Authorize(Plan(q),true);
        q.Authorize(Plan(q,id:b),true);
        var first=q.Waiting[0];
        var run=q.RunNextAsync(progress:e=>stages.Add(e.Stage));
        try { await q.RunNextAsync(); throw new Exception("未拒绝并发"); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains("正在执行")); }
        var success=await run;
        Check(success.Stage==最终成功 && !success.Pending && success.TaskId==first.TaskId,success.Report);
        Check(stages.Take(8).SequenceEqual([任务已创建,预检通过,用户已授权,已领取执行,已发送,通信确认,设备响应,回读验证]));
        Check(q.Waiting.Single().Target.Device==b && (await q.RunNextAsync()).Stage==最终成功 && q.Count==0);
        Pass("串行双目标、拒绝并发、确认和独立回读次序");
        var report=FilePath("离线报告.txt");
        success.Export(report);
        Check(File.ReadAllText(report)==success.Report && success.Report.Contains("SHA256"));
        Reject(()=>success.Export(report),"");
        Reject(()=>success.Export(file),"TXT");
        Pass("导出逐字一致、禁止覆盖");
        Check(File.ReadAllBytes(file).SequenceEqual(original) && File.ReadAllBytes(catalog).SequenceEqual(products)
            && !editor.Dirty && workspace.Tx==0);
        Pass("v3 工程、固定产品库不变、离线零发送");
        Configure(Draft().Set("S","43"));
        Reject(()=>Plan(q,仅对象与关联),"范围外");
        p=Plan(q,仅参数);
        Check(p.Preview.Contains("− 参数 S / L = 42") && p.Preview.Contains("+ 参数 S / L = 43"));
        q.Authorize(p,true);
        Check((await q.RunNextAsync()).Stage==最终成功);
        Pass("仅参数差异、越界限制和回读");
        Configure(Draft().Flag(obj,"WriteFlag",false));
        Reject(()=>Plan(q,仅参数),"范围外");
        p=Plan(q,仅对象与关联);
        Check(p.Preview.Contains("WriteFlag=Disabled"));
        q.Authorize(p,true);
        Check((await q.RunNextAsync()).Stage==最终成功);
        Pass("仅对象标志差异、越界限制和回读");

        string Find(string home,string pattern)=>Directory.GetFiles(Path.Combine(home,"Programming-Sim"),pattern).Single();
        async Task<ProgramOutcome> Trial(ProgrammingQueue queue,ProgramTrial trial=正常,
            ProgramScope scope=完整,CancellationToken token=default,Action<ProgramProgress>? step=null)
        {
            queue.Authorize(Plan(queue,scope,trial),true);
            return await queue.RunNextAsync(token,step);
        }
        using (var lab=Start(Home()))
        {
            Check(await Trial(lab,领取前失败) is {Stage:失败,Pending:false});
            Pass("替身拒绝交付不产生未决");
            using var stop=new CancellationTokenSource();
            var cancelled=await Trial(lab,token:stop.Token,step:e=>{ if (e.Stage==已领取执行) stop.Cancel(); });
            Check(cancelled.Stage==取消 && !cancelled.Pending && !cancelled.Report.Contains("已发送"),cancelled.Report);
            Pass("交付前取消不发送");
        }
        var pending=Home();
        using(var lab=Start(pending))
        {
            var result=await Trial(lab,确认后断线);
            Check(result.Stage==等待人工恢复 && result.Pending && result.Report.Contains("结果未知") &&
                result.Report.Contains("通信确认") && !result.Report.Contains("最终成功"));
            Reject(()=>Plan(lab),"未决");
            Pass("仅通信确认后断线保留未决");
        }
        string state=Find(pending,"*.state");
        byte[] once=File.ReadAllBytes(state);
        var modified=File.GetLastWriteTimeUtc(state);
        editor.Open(file);
        using(var reopened=Start(pending))
        {
            Check(reopened.Count==0);
            Reject(()=>Plan(reopened),"未决");
            Check(File.ReadAllBytes(state).SequenceEqual(once));
            Pass("重开不重放、未决阻止新计划");
            var recovered=await Trial(reopened,scope:只读恢复);
            Check(recovered.Stage==最终成功 && !recovered.Pending && !recovered.Report.Contains("已发送") &&
                File.GetLastWriteTimeUtc(state)==modified && File.ReadAllBytes(state).SequenceEqual(once),recovered.Report);
            Reject(()=>Plan(reopened,只读恢复),"未决");
            Pass("恢复只读、不可重复提交");
        }
        using(var lab=Start(Home()))
        {
            var result=await Trial(lab,响应超时);
            Check(result.Pending && result.Stage==等待人工恢复 && result.Report.Contains("模拟响应超时"));
            Pass("响应超时无隐式重试");
        }
        using(var lab=Start(Home()))
        {
            var result=await Trial(lab,回读不一致);
            Check(result.Pending && result.Stage==等待人工恢复 && result.Report.Contains("清单不一致"));
            Pass("回读不一致即使响应也不能成功");
        }
        using(var lab=Start(Home()))
        {
            using var stop=new CancellationTokenSource();
            var cancelled=await Trial(lab,token:stop.Token,step:e=>{ if (e.Stage==已发送) stop.Cancel(); });
            Check(cancelled.Stage==等待人工恢复 && cancelled.Pending && cancelled.Report.Contains("结果未知"));
            Pass("已交付取消保留未决");
        }
        foreach(var stage in new[]{已领取执行,已发送,设备响应,回读验证})
        {
            using var lab=Start(Home());
            var result=await Trial(lab,step:e=>{ if (e.Stage==stage) clock.Now+=60000; });
            Check(result.Pending==(stage!=已领取执行) && result.Stage!=最终成功 && result.Report.Contains("过期"),result.Report);
            Pass(stage+" 时间截止保护");
        }
        foreach(var pattern in new[]{"*.state","*.after.json","*.before.json","*.pending","*.read"})
        {
            foreach(bool remove in new[]{false,true})
            {
                var dir=Home();
                using var lab=Start(dir);
                var result=await Trial(lab,step:e=>
                {
                    if (e.Stage!=回读验证) return;
                    var path=Find(dir,pattern);
                    if (remove) File.Delete(path);
                    else File.AppendAllText(path,"!");
                });
                Check(result.Stage==等待人工恢复 && result.Pending &&
                    !Directory.EnumerateFiles(Path.Combine(dir,"Programming-Sim"),"*.verified").Any(),result.Report);
                Reject(()=>Plan(lab),"");
                if (pattern is "*.after.json" or "*.read") Reject(()=>Plan(lab,只读恢复),"回读");
                Pass(pattern+(remove?" 缺失":" 损坏")+" 拒绝结案及重放");
            }
        }
        {
            var dir=Home();
            using var lab=Start(dir);
            Check((await Trial(lab)).Stage==最终成功);
            string deviceFile=Find(dir,"*.state");
            byte[] prior=File.ReadAllBytes(deviceFile);
            var stale=Plan(lab);
            Check((await Trial(lab)).Stage==最终成功);
            lab.Authorize(stale,true);
            var result=await lab.RunNextAsync();
            Check(result.Stage==失败 && !result.Pending && result.Report.Contains("基线变化"),result.Report);
            Pass("已预览的替身基线变化后禁止交付");
            File.WriteAllBytes(deviceFile,prior);
            Reject(()=>Plan(lab),"回退");
            Pass("旧的有效状态文件替换最新状态拒绝");
            File.Delete(deviceFile);
            Reject(()=>Plan(lab),"缺失");
            Pass("已有历史时不能按空替身初始化");
        }
        {
            var dir=Home();
            using var lab=Start(dir);
            var result=await Trial(lab,step:e=>
            {
                if(e.Stage==回读验证) File.AppendAllText(Find(dir,"*.after.json"),"!");
            });
            Check(result.Pending && File.ReadAllText(Find(dir,"*.result.txt"))==result.Report);
            Reject(()=>Plan(lab,只读恢复),"回读证据");
            Pass("损坏的既有回读禁止新观察覆盖，未知记录持久化");
        }
        {
            var dir=Home();
            using var lab=Start(dir);
            Check((await Trial(lab,确认后断线)).Pending);
            var r1=Plan(lab,只读恢复);
            var r2=Plan(lab,只读恢复);
            lab.Authorize(r1,true);
            Check((await lab.RunNextAsync()).Stage==最终成功);
            lab.Authorize(r2,true);
            var stale=await lab.RunNextAsync();
            Check(stale.Stage!=最终成功 && !stale.Report.Contains("已发送"));
            Pass("同一意图第二张恢复许可不能重复结案");
        }
        {
            using var lab=Start(Home());
            using var second=Start(Home());
            second.Authorize(Plan(second,id:b),true);
            var busy=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release=new ManualResetEventSlim();
            var running=Trial(lab,step:e=>
            {
                if(e.Stage!=已领取执行) return;
                busy.TrySetResult();
                Check(release.Wait(TimeSpan.FromSeconds(10)));
            });
            try
            {
                await busy.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var blocked=await second.RunNextAsync();
                Check(blocked.Stage==失败 && blocked.Report.Contains("编程忙"),blocked.Report);
            }
            finally { release.Set(); }
            Check((await running).Stage==最终成功);
            Pass("跨窗口异目标共享互斥");
        }
        {
            using var lab=Start(Home());
            var result=await Trial(lab,step:e=>{ if(e.Stage==已领取执行) workspace.End(); });
            Check(result.Stage==失败 && !result.Pending && !result.Report.Contains("已发送"));
            Pass("领取后切换会话阻止交付");
            result=await Trial(lab,step:e=>{ if(e.Stage==通信确认) workspace.End(); });
            Check(result.Stage==等待人工恢复 && result.Pending);
            Pass("确认后切换会话保留未决");
        }
        {
            using var lab=Start(Home());
            var result=await Trial(lab,step:e=>{ if(e.Stage==设备响应) editor.Open(file); });
            Check(result.Stage==等待人工恢复 && result.Pending && !result.Report.Contains("最终成功"));
            Pass("执行中重开工程失效");
            var old=Plan(lab,只读恢复);
            editor.Apply(editor.Info(P().Data.Name,"不能用新修订恢复"),true);
            Reject(()=>lab.Authorize(old,true),"变化");
            editor.Open(file,true);
            Pass("恢复前修订变化拒绝");
        }
        {
            using var lab=Start(Home());
            byte[] current=File.ReadAllBytes(file);
            p=Plan(lab);
            File.AppendAllText(file," ");
            Reject(()=>lab.Authorize(p,true),"变化");
            File.WriteAllBytes(file,current);
            Pass("磁盘工程摘要变化拒绝");
        }
        {
            using var lab=Start(Home());
            var prior=File.ReadAllBytes(catalog);
            // 使用真实、完整但尚未固定设备的同版产品库。
            string unbound=Home();
            var empty=ProductLibrary.Open(unbound);
            empty.Commit(empty.PreviewImport(package),true);
            p=Plan(lab);
            File.Copy(Path.Combine(unbound,"products.json"),catalog,true);
            Reject(()=>lab.Authorize(p,true),"产品库");
            Reject(()=>Plan(lab),"固定产品");
            File.WriteAllBytes(catalog,prior);
            Pass("同版有效库撤销固定引用拒绝");
        }
        {
            using var lab=Start(Home());
            var closed=Plan(lab);
            lab.Dispose();
            Reject(()=>lab.Authorize(closed,true),"会话");
            Pass("退出窗口使未入队授权失效");
        }
        {
            using var lab=Start(Home());
            using var stop=new CancellationTokenSource();
            var cancelled=Plan(lab);
            stop.Cancel();
            try { lab.Authorize(cancelled,true,stop.Token); throw new Exception("取消后仍入队"); }
            catch(OperationCanceledException) { Check(lab.Count==0); }
            Pass("取消入队不得遗留任务");
        }
        {
            var dir=Home();
            using var lab=Start(dir);
            using var stop=new CancellationTokenSource();
            var result=await Trial(lab,token:stop.Token,step:e=>{ if(e.Stage==回读验证) stop.Cancel(); });
            Check(result.Pending && result.Stage==等待人工恢复);
            var read=await Trial(lab,scope:只读恢复);
            Check(read.Stage==最终成功 && !read.Report.Contains("已发送"));
            Pass("回读时取消，重新独立读取后才结案");
        }
        {
            using var lab=Start(Home());
            var valid=Plan(lab);
            using var second=Start(Home());
            var foreign=Plan(second);
            Reject(()=>lab.Authorize(foreign,true),"跨窗口");
            lab.Authorize(valid,true);
            lab.Dispose();
            Check(lab.Count==0 && second.Count==0);
            Pass("跨会话拒绝、退出不带出待执行项");
        }
        Configure(Draft().Set("R","0"));
        Reject(()=>Plan(q),"停用");
        Pass("动态对象停用保留关联、阻止计划");
        Configure(Draft().Set("R","1").Associate(obj,P().Get(group),false));
        InvalidTarget("硬件标识不符",target with {Product=target.Product with { Hardware="H2" }});
        InvalidTarget("硬件与应用映射不符",target with {Product=target.Product with { Assignment="HP2" }});
        InvalidTarget("订货号不符",target with {OrderNumber="K2"});
        InvalidTarget("候选原包摘要不符",target with {Digest="其他原包"});
        Reject(()=>Plan(q,(ProgramScope)99),"未定义");
        Reject(()=>Plan(q,trial:(ProgramTrial)99),"未定义");
        Pass("未知范围与未知演练场景拒绝");
        p=Plan(q,仅对象与关联);
        Check(p.Preview.Contains("− 关联 APP_O-1 #1 → 1/1/1") && p.Scope==仅对象与关联);
        q.Authorize(p,true);
        Check((await q.RunNextAsync()).Stage==最终成功);
        Pass("仅对象与关联计划解除组地址并独立核对");
        Configure(Draft().Associate(obj,P().Get(group),true));
        Reject(()=>Plan(q,仅参数),"范围外");
        p=Plan(q,仅对象与关联);
        Check(p.Preview.Contains("+ 关联 APP_O-1 #1 → 1/1/1"));
        q.Authorize(p,true);
        Check((await q.RunNextAsync()).Stage==最终成功);
        Pass("恢复关联不能借参数范围交付");
        {
            var port=new Port();
            using var lab=Start(Home());
            var prior=Plan(lab);
            await using (var live=new OnlineWorkspace(port,new(Transport.Usb,"模拟")) { Projects=workspace.Projects })
            {
                live.Connect();
                await port.Ready;
                Reject(()=>Plan(lab),"断开在线接口");
                Check(port.Sends==0);
            }
            Reject(()=>lab.Authorize(prior,true),"会话");
            Check(port.Sends==0 && lab.Count==0);
            Pass("模拟在线接入拒绝预览、断开后原许可失效、端口零发送");
        }
        {
            var port=new Port();
            using var lab=Start(Home());
            await using var live=new OnlineWorkspace(port,new(Transport.Usb,"模拟")) { Projects=workspace.Projects };
            bool blocked=false;
            var result=await Trial(lab,step:e=>
            {
                if (e.Stage!=已领取执行) return;
                Reject(live.Connect,"编程事务");
                blocked=true;
            });
            Check(blocked && port.Sends==0 && result.Stage==最终成功,result.Report);
            Pass("演练领取后阻止在线接入且不触发发送");
        }
        {
            var dir=Home();
            using var lab=Start(dir);
            var unknown=await Trial(lab,确认后断线);
            Reject(()=>Plan(lab,只读恢复,响应超时),"不允许注入故障");
            var read=Plan(lab,只读恢复);
            Check(read.Scope==只读恢复 && read.Trial==正常 && read.Preview.Contains(unknown.TaskId.ToString()) &&
                read.Preview.Contains("原任务") && read.Preview.Contains("确认后断线") && read.Preview.Contains("禁止重写"));
            lab.Authorize(read,true);
            Check(await lab.RunNextAsync() is {Stage:最终成功,Pending:false});
            Pass("恢复任务显示原始故障且拒绝新故障注入");
        }
        Check(count==80);
        Check(workspace.Tx==0);
        Console.WriteLine($"M13 专项合计 {count} 组，离线实发 0");
    }
}
