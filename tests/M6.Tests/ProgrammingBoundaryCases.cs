using Knx.Application;
using Knx.Offline;
using Knx.Projects;
using static Knx.Application.ProgramStage;
using static Knx.Application.ProgramScope;
using static Knx.Application.ProgramTrial;

internal static partial class Program
{
    // 每项只使用独立临时工程、受控产品副本和本机替身。相同入口可与第一轮程序集做逐行对照。
    private sealed class ProgramLab
    {
        public readonly string Home,Store,Project,Package,Products,Library,State;
        public readonly OfflineWorkspace Workspace=new(new SampleSource());
        public readonly LabTime Clock=new();
        public readonly Guid Device;
        public Action? OnCheck;
        public ProgramLab(string home,bool reopen=false)
        {
            Home=home;
            Directory.CreateDirectory(Home);
            Store=Path.Combine(Home,"Programming-Sim");
            Project=Path.Combine(Home,"编程.knxwork");
            Package=Path.Combine(Home,"编程.knxprod");
            Products=Path.Combine(Home,"编程产品");
            Library=Path.Combine(Products,"products.json");
            var editor=Workspace.Projects.Editor;
            if (reopen)
            {
                editor.Open(Project);
                Device=editor.Current!.Data.Nodes.Single(n=>n.Kind==Kind.设备 && n.Number==1).Id;
            }
            else
            {
                editor.Create("模拟隔离线");
                Guid Add(Kind kind,Guid parent=default,int number=1,string dpt="")
                {
                    var node=new Node(Guid.NewGuid(),kind,kind.ToString(),parent,number,Dpt:dpt);
                    editor.Apply(editor.Add(node),true);
                    return node.Id;
                }
                var line=Add(Kind.线路,Add(Kind.区域));
                Device=Add(Kind.设备,line);
                var b=Add(Kind.设备,line,2);
                var group=Add(Kind.组地址,Add(Kind.中组,Add(Kind.主组)),1,"1.001");
                editor.Save(Project);
                ProgrammingSample(Package);
                var db=ProductLibrary.Open(Products);
                db=db.Commit(db.PreviewImport(Package),true);
                foreach(var id in new[]{Device,b})
                    db=db.Commit(db.PreviewBind(editor.Current!,id,db.Entries.Single()),true,editor.Current);
                var project=editor.Current!;
                var draft=DeviceDraft.Open(project,project.Get(Device),db,Package)
                    .Set("S","42").Associate("APP_O-1",project.Get(group),true);
                editor.Apply(editor.Configure(draft),true);
                editor.Save(confirmUpgrade:true);
            }
            State=Path.Combine(Store,"SIM-"+Device.ToString("N")+".state");
        }

        public static ProgramLab Copy(string home,string source)
        {
            Directory.CreateDirectory(Path.Combine(home,"编程产品"));
            foreach(string name in new[]{"编程.knxwork","编程.knxprod",Path.Combine("编程产品","products.json")})
                File.Copy(Path.Combine(source,name),Path.Combine(home,name));
            return new(home,true);
        }
        public ProgrammingQueue Queue()=>new(Workspace,Products,Home,()=>{ OnCheck?.Invoke();return true; },Clock);
        public ProgrammingPlan Plan(ProgrammingQueue queue,ProgramScope scope=完整,ProgramTrial trial=正常)=>
            queue.Preview(Device,Package,[queue.Fixture(Device)],scope,trial);
        public async Task<ProgramOutcome> Trial(ProgrammingQueue queue,ProgramScope scope=完整,
            ProgramTrial trial=正常,CancellationToken token=default,Action<ProgramProgress>? step=null)
        {
            queue.Authorize(Plan(queue,scope,trial),true);
            return await queue.RunNextAsync(token,step);
        }
        public string[] All(string mask)=>Directory.GetFiles(Store,mask).Order(StringComparer.Ordinal).ToArray();
        public string One(string mask)=>All(mask).Single();
        public bool CanPlan(ProgramScope scope=完整)
        {
            using var q=Queue();
            try { Plan(q,scope);return true; }
            catch(Exception ex) when (Rejection(ex)) {return false;}
        }
        public bool CanSubmit()
        {
            using var q=Queue();
            try
            {
                q.Authorize(Plan(q),true);
                return q.CancelWaiting().Length==1;
            }
            catch(Exception ex) when(Rejection(ex)){return false;}
        }
        public byte[] Current()=>File.Exists(State) ? File.ReadAllBytes(State) : [];
        public byte[][] Originals()=>[File.ReadAllBytes(Project),File.ReadAllBytes(Package),File.ReadAllBytes(Library)];
    }

    private static bool Rejection(Exception ex)=>ex is InvalidOperationException or IOException or
        InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException;
    private static int Bit(bool b)=>b?1:0;

    private static async Task ProgrammingBoundaries(string? seed=null)
    {
        var failures=new List<int>();
        int count=0;
        var sample=seed??new ProgramLab(FilePath("共用输入")).Home;
        // 01～05、06～16 固定为 00 原始核验次序。每次都做真实的后续预览，不能只检查内存中的 Pending。
        async Task Compare(string condition,Func<ProgramLab,Task<Boundary>> action)
        {
            var lab=ProgramLab.Copy(FilePath("专项-"+(++count)),sample);
            var before=lab.Originals();
            var result=await action(lab);
            bool next=lab.CanSubmit();
            int reads=lab.All("*.read").Length,raw=lab.All("*.after.json").Length;
            int attempts=lab.All("*.0001.step").Length; // 每次尝试有一份开始记录。
            int modified=before.Zip(lab.Originals()).Count(p=>!p.First.SequenceEqual(p.Second));
            bool pending=lab.All("*.pending").Length!=0;
            bool ok=result.Expected && modified==0 && lab.Workspace.Tx==0 &&
                !lab.Workspace.Projects.Editor.Dirty && !lab.All("*.tmp").Any() &&
                (result.Allow==null || result.Allow==next) && (result.Pending==null || result.Pending==pending);
            if (!ok) failures.Add(count);
            Console.WriteLine($"编程对照|{count:D2}|{condition}|{result.Outcome}|{Bit(result.Sent)}|{Bit(result.Changed)}|"+
                $"{Bit(pending)}|{attempts}/{reads}/{raw}|{Bit(next)}|{modified}|{lab.Workspace.Tx}|{(ok?"通过":"偏离")}");
        }

        async Task ReadCase(string name,string fault,bool recoverable=false)
        {
            await Compare(name,async lab=>
            {
                using var stop=new CancellationTokenSource();
                void Lose(string mask)=>File.Delete(lab.One(mask));
                using(var first=lab.Queue())
                {
                    var failed=await lab.Trial(first,trial:fault=="断线"?确认后断线:正常,token:stop.Token,step:p=>
                    {
                        if(p.Stage!=回读验证)return;
                        if(fault is "双失" or "原件") Lose("*.after.json");
                        if(fault is "双失" or "登记") Lose("*.read");
                        if(fault is not ("双失" or "原件" or "登记"))stop.Cancel();
                    });
                    Check(failed is {Pending:true,Stage:等待人工恢复} && !lab.CanPlan(),failed.Report);
                }
                var state=lab.Current();
                var time=File.GetLastWriteTimeUtc(lab.State);
                using var q=lab.Queue();
                int observations=0;
                ProgramOutcome? outcome=null;
                if(fault=="多次")
                {
                    string old=lab.One("*.read");
                    using var cancel=new CancellationTokenSource();
                    var again=await lab.Trial(q,只读恢复,token:cancel.Token,step:e=>
                    { if(e.Stage==回读验证)cancel.Cancel(); });
                    Check(again.Pending && lab.All("*.after.json").Length==2);
                    File.Delete(old);File.Delete(old[..^5]+".after.json");
                }
                try
                {
                    q.Authorize(lab.Plan(q,只读恢复),true);
                    if(fault=="领取前") { Lose("*.read");Lose("*.after.json"); }
                    outcome=await q.RunNextAsync(progress:p=>{ if(p.Stage==回读验证)observations++; });
                }
                catch(Exception ex) when(Rejection(ex) && fault!="领取前") { }
                bool changed=!state.SequenceEqual(lab.Current()) || time!=File.GetLastWriteTimeUtc(lab.State);
                bool sent=outcome?.Report.Contains("已发送")==true;
                bool ok=!sent && !changed && (recoverable
                    ? outcome is {Stage:最终成功,Pending:false} && observations==1 && lab.All("*.after.json").Length==(fault=="断线"?1:2)
                    : observations==0 && (outcome==null || outcome is {Pending:true,Stage:等待人工恢复}));
                return new(outcome?.Stage.ToString()??"预览拒绝",sent,changed,ok,recoverable,!recoverable);
            });
        }

        async Task Delivery(string name,ProgramScope scope,string fault)
        {
            await Compare(name,async lab=>
            {
                using var q=lab.Queue();
                if(scope!=完整) Check((await lab.Trial(q)).Stage==最终成功);
                var plan=lab.Plan(q,scope);
                var state=lab.Current();
                var originals=lab.Originals();
                var files=new[]{lab.Project,lab.Package,lab.Library};
                bool injected=false;
                Exception? injectionError=null;
                using var stop=new CancellationTokenSource();
                FileStream? locked=null;
                lab.OnCheck=()=>
                {
                    if(injected || lab.All("*.tmp").Length==0)return;
                    injected=true;
                    try
                    {
                        void Break(string path)=>File.AppendAllText(path,"!");
                        switch(fault)
                        {
                            case "前置": Break(lab.One("*."+plan.TaskId.ToString("N")+".before.json"));break;
                            case "意图": Break(lab.One("*.pending"));break;
                            case "状态": Break(lab.State);break;
                            case "删除": File.Delete(lab.State);break;
                            case "新增": File.WriteAllText(lab.State,"新出现");break;
                            case "原包": Break(lab.Package);break;
                            case "工程": Break(lab.Project);break;
                            case "产品库": Break(lab.Library);break;
                            case "结案": Break(lab.One("*.verified"));break;
                            case "旧读": Break(lab.One("*.after.json"));break;
                            case "旧登记": Break(lab.One("*.read"));break;
                            case "替换": File.Delete(lab.State);File.WriteAllText(lab.State,"其他状态");break;
                            case "暂存": Break(lab.One("*.tmp"));break;
                            case "占用": locked=File.Open(lab.State,FileMode.Open,FileAccess.ReadWrite,FileShare.None);break;
                            case "取消": stop.Cancel();break;
                            case "超时": lab.Clock.Now+=60000;break;
                            case "会话": lab.Workspace.End();break;
                            case "正常": break;
                            default: throw new InvalidOperationException(fault);
                        }
                        if(locked==null)state=lab.Current();
                    }
                    catch(Exception ex) { injectionError=ex; throw; }
                };
                q.Authorize(plan,true);
                ProgramOutcome outcome;
                try {outcome=await q.RunNextAsync(stop.Token);}
                finally {locked?.Dispose();lab.OnCheck=null;}
                Check(injected && injectionError==null,injectionError?.Message??name);
                bool sent=outcome.Report.Contains("已发送");
                bool changed=!lab.Current().SequenceEqual(state);
                // 仅撤销测试本身对副本注入的单个字节，任何额外差异均失败。
                for(int i=0;i<3;i++)
                    if(fault==new[]{"工程","原包","产品库"}[i])
                    {
                        Check(File.ReadAllBytes(files[i]).SequenceEqual(originals[i].Append((byte)'!')));
                        File.WriteAllBytes(files[i],originals[i]);
                    }
                bool success=fault=="正常";
                bool damaged=fault is "前置" or "意图";
                bool allow=success || fault is "原包" or "工程" or "产品库" or "占用" or "会话" or "取消" or "超时" or "暂存";
                bool ok=success ? outcome.Stage==最终成功 && changed && sent :
                    !sent && !changed && outcome.Stage==(damaged ? 等待人工恢复 : fault=="取消"?取消:失败);
                return new(outcome.Stage.ToString(),sent,changed,ok && outcome.Pending==damaged,allow,damaged);
            });
        }
        await ReadCase("回读时整对丢失后重开","双失");
        await ReadCase("恢复授权后整对丢失","领取前");
        await ReadCase("回读时仅原件丢失","原件");
        await ReadCase("确认后断线尚未读","断线",true);
        await ReadCase("回读时取消原件完整","取消",true);
        await Delivery("参数前置追加",仅参数,"前置");
        await Delivery("参数未决追加",仅参数,"意图");
        await Delivery("参数旧状态追加",仅参数,"状态");
        await Delivery("对象旧状态删除",仅对象与关联,"删除");
        await Delivery("对象原包追加",仅对象与关联,"原包");
        await Delivery("对象工程追加",仅对象与关联,"工程");
        await Delivery("对象旧结案追加",仅对象与关联,"结案");
        await Delivery("对象旧原件追加",仅对象与关联,"旧读");
        await Delivery("首次完整出现额外状态",完整,"新增");
        await Delivery("参数正常",仅参数,"正常");
        await Delivery("对象正常",仅对象与关联,"正常");
        await ReadCase("回读时仅登记丢失","登记");
        await ReadCase("多轮恢复首对丢失","多次");
        await Delivery("对象旧登记追加",仅对象与关联,"旧登记");
        await Delivery("完整暂存内容变化",完整,"暂存");
        await Delivery("参数库变化",仅参数,"产品库");
        await Delivery("参数旧状态替换",仅参数,"替换");
        await Delivery("对象旧状态占用",仅对象与关联,"占用");
        await Delivery("完整暂存后取消",完整,"取消");
        await Delivery("完整暂存后过期",完整,"超时");
        await Delivery("完整暂存后切换会话",完整,"会话");
        await Compare("归档链早期整对丢失",async lab=>
        {
            using var q=lab.Queue();
            Check((await lab.Trial(q)).Stage==最终成功);
            string old=lab.One("*.read");
            Check((await lab.Trial(q,仅参数)).Stage==最终成功);
            var state=lab.Current();
            File.Delete(old);
            File.Delete(old[..^5]+".after.json");
            return new("重查历史",false,!state.SequenceEqual(lab.Current()),!lab.CanPlan(),false,false);
        });
        foreach(string fault in new[]{"复制为另一尝试","同任务跨尝试互换","多次后早期原件损坏","历史未决回退","恢复授权后另一次已读","归档前丢失早期证据"})
        {
            await Compare(fault,async lab=>
            {
                using var q=lab.Queue();
                using var stop=new CancellationTokenSource();
                byte[]? head=null;
                var first=await lab.Trial(q,token:stop.Token,step:p=>
                {
                    if(p.Stage==设备响应)head=File.ReadAllBytes(lab.One("*.pending"));
                    if(p.Stage==回读验证)stop.Cancel();
                });
                Check(first.Pending && head!=null);
                string pending=lab.One("*.pending");
                string old=lab.One("*.read");
                string original=lab.One("*.after.json");
                byte[] state=lab.Current();
                using var other=lab.Queue();
                if(fault=="恢复授权后另一次已读")other.Authorize(lab.Plan(other,只读恢复),true);
                if(fault=="复制为另一尝试")
                {
                    string extra=old[..^37]+Guid.NewGuid().ToString("N");
                    File.Copy(old,extra+".read");
                    File.Copy(original,extra+".after.json");
                }
                else if(fault=="历史未决回退") File.WriteAllBytes(pending,head!);
                else if(fault!="归档前丢失早期证据")
                {
                    using var cancel=new CancellationTokenSource();
                    Check((await lab.Trial(q,只读恢复,token:cancel.Token,step:p=>
                        {if(p.Stage==回读验证)cancel.Cancel();})).Pending);
                    if(fault=="同任务跨尝试互换")
                    {
                        File.Copy(old,lab.All("*.read").Single(p=>p!=old),true);
                        File.Copy(original,lab.All("*.after.json").Single(p=>p!=original),true);
                    }
                    if(fault=="多次后早期原件损坏") File.WriteAllText(original,"{");
                }
                ProgramOutcome? result=null;
                if(fault=="恢复授权后另一次已读")result=await other.RunNextAsync();
                else if(fault=="归档前丢失早期证据")result=await lab.Trial(q,只读恢复,step:p=>
                {
                    if(p.Stage==回读验证){File.Delete(old);File.Delete(original);}
                });
                else if(lab.CanPlan(只读恢复))result=await lab.Trial(q,只读恢复);
                bool sent=result?.Report.Contains("已发送")==true;
                bool changed=!lab.Current().SequenceEqual(state);
                bool ok=!changed && !sent && (result==null || result is {Stage:等待人工恢复,Pending:true}) &&
                    (fault!="恢复授权后另一次已读" || lab.All("*.read").Length==2);
                return new(result?.Stage.ToString()??"预览拒绝",sent,changed,ok,false,true);
            });
        }
        await Compare("跨工作区同目录租约竞争",async lab=>
        {
            using var first=lab.Queue();
            var rival=new ProgramLab(lab.Home,true);
            using var other=rival.Queue();
            other.Authorize(rival.Plan(other),true);
            ProgramOutcome? blocked=null;
            var result=await lab.Trial(first,step:p=>
            {
                if(p.Stage==已领取执行)blocked=other.RunNextAsync().GetAwaiter().GetResult();
            });
            bool ok=blocked is {Stage:失败} && !blocked.Report.Contains("已发送") &&
                other.Count==0 && rival.Workspace.Tx==0 && result.Stage==最终成功 && lab.All("*.verified").Length==1;
            return new($"{result.Stage}/{blocked?.Stage}",result.Report.Contains("已发送"),lab.Current().Length>0,ok,true,false);
        });
        await Compare("领取后取消并拒绝再授权",async lab=>
        {
            using var q=lab.Queue();
            using var stop=new CancellationTokenSource();
            var plan=lab.Plan(q);
            q.Authorize(plan,true);
            var result=await q.RunNextAsync(stop.Token,p=>{if(p.Stage==已领取执行)stop.Cancel();});
            bool denied=false;
            try {q.Authorize(plan,true);} catch(InvalidOperationException){denied=true;}
            return new(result.Stage.ToString(),result.Report.Contains("已发送"),lab.Current().Length!=0,
                denied && result.Stage==取消 && lab.Current().Length==0,true,false);
        });
        await Compare("原件路径在观察前冲突",async lab=>
        {
            using var q=lab.Queue();
            var result=await lab.Trial(q,step:p=>
            {
                if(p.Stage==设备响应)
                    Directory.CreateDirectory(lab.One("*.pending")+$".{p.TaskId:N}.{p.TaskId:N}.after.json");
            });
            bool ok=result is {Stage:等待人工恢复,Pending:true} && !lab.CanPlan(只读恢复) &&
                lab.All("*.read").Length==0 && lab.All("*.after.json").Length==0;
            return new(result.Stage.ToString(),result.Report.Contains("已发送"),lab.Current().Length>0,ok,false,true);
        });
        Check(count==36);
        if (seed==null)
        {
            // 只有 v2 有阶段链。以下各项必须保留封存的未决，不能依赖下一次成功观察修复。
            foreach(string fault in new[]{"阶段截断","阶段丢失","阶段分叉","错误任务","错误会话","尝试重复","链头更新残留","删除整条尝试"})
            {
                await Compare(fault,async lab=>
                {
                    using var q=lab.Queue();
                    async Task Interrupt(ProgramScope scope)
                    {
                        using var stop=new CancellationTokenSource();
                        var result=await lab.Trial(q,scope,token:stop.Token,step:p=>{if(p.Stage==回读验证)stop.Cancel();});
                        Check(result.Pending);
                    }
                    await Interrupt(完整);
                    var state=lab.Current();
                    var path=lab.One("*.0001.step");
                    var start=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(path))!;
                    switch(fault)
                    {
                        case "阶段截断": File.WriteAllBytes(lab.One("*.0002.step"),[]);break;
                        case "阶段丢失": File.Delete(lab.One("*.0003.step"));break;
                        case "阶段分叉": File.Copy(path,path+".step");break;
                        case "错误任务":
                        case "错误会话":
                            start[fault=="错误任务"?"Operation":"Reader"]=Guid.NewGuid();
                            File.WriteAllText(path,start.ToJsonString());
                            break;
                        case "尝试重复":
                            await Interrupt(只读恢复);
                            var second=lab.All("*.0001.step").Single(p=>p!=path);
                            var data=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(second))!;
                            data["Attempt"]=start["Attempt"]!.DeepClone();
                            File.WriteAllText(second,data.ToJsonString());
                            break;
                        case "链头更新残留":File.Copy(lab.One("*.pending"),path+".next");break;
                        case "删除整条尝试":
                            foreach(var f in lab.All("*.step").Concat(lab.All("*.read")).Concat(lab.All("*.after.json")))File.Delete(f);
                            break;
                    }
                    bool blocked=!lab.CanPlan(只读恢复);
                    bool changed=!lab.Current().SequenceEqual(state);
                    return new(blocked?"预览拒绝":"未拦截",false,changed,blocked && !changed,false,true);
                });
            }
            await Compare("只读前态禁止替换",async lab=>
            {
                using var q=lab.Queue();
                Check((await lab.Trial(q)).Stage==最终成功);
                var state=lab.Current();
                bool hit=false;
                lab.OnCheck=()=>
                {
                    if(hit || lab.All("*.tmp").Length==0)return;
                    hit=true;
                    File.SetAttributes(lab.State,FileAttributes.ReadOnly);
                };
                ProgramOutcome result;
                try {result=await lab.Trial(q,仅参数);}
                finally {lab.OnCheck=null;File.SetAttributes(lab.State,FileAttributes.Normal);}
                bool changed=!state.SequenceEqual(lab.Current());
                bool sent=result.Report.Contains("已发送");
                return new(result.Stage.ToString(),sent,changed,hit && !sent && !changed && result.Stage==失败,true,false);
            });
            foreach(bool original in new[]{false,true})
            {
                await Compare(original?"原件写入失败":"登记写入失败",async lab=>
                {
                    using var q=lab.Queue();
                    var plan=lab.Plan(q);
                    q.Authorize(plan,true);
                    string suffix=original?".after.json":".read";
                    bool hit=false;
                    using var fault=new PointListener(original?"原件前":"已登记尝试",()=>
                    {
                        Directory.CreateDirectory(lab.One("*.pending")+$".{plan.TaskId:N}.{plan.TaskId:N}"+suffix);
                        hit=true;
                    });
                    System.Diagnostics.Trace.Listeners.Add(fault);
                    ProgramOutcome result;
                    try {result=await q.RunNextAsync();}
                    finally {System.Diagnostics.Trace.Listeners.Remove(fault);}
                    bool ok=hit && result.Pending && !lab.CanPlan(只读恢复) && lab.All("*.0001.step").Length==1 &&
                        lab.All("*.read").Length==Bit(original) && lab.All("*.after.json").Length==0;
                    return new(result.Stage.ToString(),result.Report.Contains("已发送"),lab.Current().Length>0,ok,false,true);
                });
            }
            await Compare("旧版无链头保留隔离",async lab=>
            {
                using var q=lab.Queue();
                Check((await lab.Trial(q,trial:确认后断线)).Pending);
                // 按 v1 的实际字段顺序与摘要规则重建旧格式，不依赖校验和错误触发拒绝。
                var pending=lab.One("*.pending");
                var before=lab.One("*.before.json");
                string header=File.ReadAllText(pending);
                string body=File.ReadAllText(before);
                string source=header[..header.IndexOf(",\"EvidenceHash\":",StringComparison.Ordinal)]+"}";
                byte[] raw=System.Text.Encoding.UTF8.GetBytes(body.Replace("\"Version\":2,\"Operation\"","\"Version\":1,\"Operation\"")
                    .Replace(",\"PreviousSeal\":\"\"}","}"));
                byte[] data=System.Text.Encoding.UTF8.GetBytes(source);
                string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([..data,..raw]));
                byte[] legacy=System.Text.Encoding.UTF8.GetBytes(source[..^1]+",\"EvidenceHash\":\""+digest+"\"}");
                File.WriteAllBytes(before,raw);
                File.WriteAllBytes(pending,legacy);
                var state=lab.Current();
                bool blocked=false;
                try {lab.Plan(q,只读恢复);}
                catch(InvalidDataException ex) when(ex.Message.Contains("旧版编程记录")){blocked=true;}
                bool kept=File.ReadAllBytes(pending).SequenceEqual(legacy) && File.ReadAllBytes(before).SequenceEqual(raw);
                return new("旧版隔离",false,!state.SequenceEqual(lab.Current()),blocked && kept,false,true);
            });
            foreach(var (point,steps,reads,raw,canRead,closed) in new[]
                {
                    ("领取后",0,0,0,true,false), ("已登记尝试",1,0,0,false,false),
                    ("已写登记",1,1,0,false,false), ("原件前",2,1,0,false,false),
                    ("已写原件",2,1,1,false,false), ("尝试完成",3,1,1,true,false),
                    ("归档前",3,1,1,true,false), ("归档后",3,1,1,false,true)
                })
            {
                await Compare("子进程退出"+point,async lab=>
                {
                    using (var q=lab.Queue()) Check((await lab.Trial(q,trial:确认后断线)).Pending);
                    var state=lab.Current();
                    var time=File.GetLastWriteTimeUtc(lab.State);
                    var start=new System.Diagnostics.ProcessStartInfo("dotnet")
                    {
                        UseShellExecute=false,
                        ArgumentList={typeof(Program).Assembly.Location,"--m13-child",lab.Home,point}
                    };
                    using var child=System.Diagnostics.Process.Start(start)!;
                    try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
                    catch(TimeoutException) {child.Kill(true);throw;}
                    Check(child.ExitCode==73,point+" 未命中退出点 "+child.ExitCode);
                    var again=new ProgramLab(lab.Home,true);
                    bool initial=again.All("*.step").Length==steps && again.All("*.read").Length==reads &&
                        again.All("*.after.json").Length==raw && again.All("*.verified").Length==Bit(closed) &&
                        again.CanPlan()==closed && again.CanPlan(只读恢复)==canRead;
                    ProgramOutcome? result=null;
                    if(canRead)
                    {
                        using var manual=again.Queue();
                        result=await again.Trial(manual,只读恢复);
                    }
                    bool changed=!state.SequenceEqual(lab.Current()) || time!=File.GetLastWriteTimeUtc(lab.State);
                    bool sent=result?.Report.Contains("已发送")==true;
                    bool ok=initial && !changed && !sent && again.Workspace.Tx==0 &&
                        (!canRead || result?.Stage==最终成功) && lab.All("*.after.json").Length==raw+Bit(canRead);
                    return new(closed?"已归档":result?.Stage.ToString()??"保留隔离",sent,changed,ok,
                        closed || canRead,!closed && !canRead);
                });
            }
            await Compare("等内容替换且时间变化",async lab=>
            {
                using var q=lab.Queue();
                Check((await lab.Trial(q)).Stage==最终成功);
                byte[] state=lab.Current();
                bool hit=false;
                lab.OnCheck=()=>
                {
                    if (hit || lab.All("*.tmp").Length==0)return;
                    hit=true;
                    var timestamp=File.GetLastWriteTimeUtc(lab.State);
                    File.Delete(lab.State);
                    File.WriteAllBytes(lab.State,state);
                    File.SetLastWriteTimeUtc(lab.State,timestamp.AddMinutes(-2));
                };
                var result=await lab.Trial(q,仅参数);
                lab.OnCheck=null;
                bool same=state.SequenceEqual(lab.Current());
                bool sent=result.Report.Contains("已发送");
                return new(result.Stage.ToString(),sent,!same,hit && !sent && same && result.Stage==失败,true,false);
            });
            foreach(bool occupy in new[]{false,true})
            {
                await Compare(occupy?"发布时占位不得覆盖":"前态移出后取消复位",async lab=>
                {
                    using var stop=new CancellationTokenSource();
                    bool hit=false;
                    byte[] prior=[];
                    byte[] competitor=[1,2,3];
                    var clock=new CommitClock(()=>
                    {
                        if (hit || !Directory.Exists(lab.Store) || lab.All("*.tmp.prior").Length!=1)return;
                        Check(!File.Exists(lab.State));
                        hit=true;
                        if(occupy)File.WriteAllBytes(lab.State,competitor);
                        else stop.Cancel();
                    });
                    using var q=new ProgrammingQueue(lab.Workspace,lab.Products,lab.Home,()=>true,clock);
                    Check((await lab.Trial(q)).Stage==最终成功);
                    prior=lab.Current();
                    var result=await lab.Trial(q,仅对象与关联,token:stop.Token);
                    bool same=lab.Current().SequenceEqual(occupy?competitor:prior);
                    bool sent=result.Report.Contains("已发送");
                    bool safe=occupy
                        ? result.Pending && result.Report.Contains("结果未知") && lab.All("*.not-sent").Length==0 &&
                            File.ReadAllBytes(lab.One("*.tmp.prior")).SequenceEqual(prior) && !lab.CanPlan(只读恢复)
                        : !result.Pending && result.Stage==取消 && lab.All("*.tmp.prior").Length==0 &&
                            lab.All("*.not-sent").Length==1;
                    return new(result.Stage.ToString(),sent,!same,hit && !sent && same && safe,!occupy,occupy);
                });
            }
            await Compare("归档核对期间取消",async lab=>
            {
                using var q=lab.Queue();
                using var stop=new CancellationTokenSource();
                using var fault=new PointListener("归档前",stop.Cancel);
                System.Diagnostics.Trace.Listeners.Add(fault);
                ProgramOutcome result;
                try {result=await lab.Trial(q,token:stop.Token);}
                finally {System.Diagnostics.Trace.Listeners.Remove(fault);}
                bool ok=stop.IsCancellationRequested && result.Pending && result.Stage==等待人工恢复 &&
                    lab.CanPlan(只读恢复) && lab.All("*.verified").Length==0;
                return new(result.Stage.ToString(),result.Report.Contains("已发送"),lab.Current().Length>0,ok,false,true);
            });
            Check(count==60);
        }
        Console.WriteLine($"M13 第二轮专项 {count-failures.Count}/{count}"+(failures.Count==0?"":$"，偏离 {string.Join(",",failures)}"));
        Check(failures.Count==0);
    }

    // 子进程在指定落盘点直接退出，不执行队列清理、异常处理或补写。父进程持有唯一的临时夹具。
    private sealed class CommitClock(Action check) : TimeProvider, IProgrammingTimestamp
    {
        private readonly long _ticks=0;
        public ref readonly long Timestamp=>ref _ticks;
        public override long GetTimestamp(){check();return 0;}
    }

    private sealed class PointListener(string point,Action action) : System.Diagnostics.TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if(message=="M13 "+point)action();
        }
    }
    private static async Task CrashChild(string home,string point)
    {
        string root=Path.GetFullPath(home);
        Check(Path.GetFileName(root).StartsWith("专项-",StringComparison.Ordinal) &&
            Path.GetFileName(Path.GetDirectoryName(root))!.StartsWith("M6-",StringComparison.Ordinal) &&
            Path.GetRelativePath(Path.GetTempPath(),root).Split(Path.DirectorySeparatorChar).Length==2);
        var lab=new ProgramLab(root,true);
        using var q=lab.Queue();
        using var listener=new PointListener(point,()=>{Check(lab.Workspace.Tx==0);Environment.Exit(73);});
        System.Diagnostics.Trace.Listeners.Add(listener);
        var result=await lab.Trial(q,只读恢复,step:p=>
        {
            Check(lab.Workspace.Tx==0);
            if(point=="领取后" && p.Stage==已领取执行)Environment.Exit(73);
        });
        throw new InvalidOperationException(point+" 未到达 "+result.Report);
    }

    private sealed record Boundary(string Outcome,bool Sent,bool Changed,bool Expected,bool? Allow,bool? Pending);
}
