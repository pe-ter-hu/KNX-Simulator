using System.Diagnostics;
using Knx.Application;
using static Knx.Application.ProgramScope;
using static Knx.Application.ProgramStage;

internal static partial class Program
{
    // 保持 a1844e4 的普通 LabTime 行为，不提供被动计数。
    private sealed class LegacyTime : TimeProvider
    {
        public long Now;
        public override long GetTimestamp()=>Now;
        public override long TimestampFrequency=>1000;
    }

    private sealed class SplitClock : TimeProvider,IProgrammingTimestamp
    {
        private readonly long _ticks=0;
        public ref readonly long Timestamp=>ref _ticks;
        public override long GetTimestamp()=>1;
        public override long TimestampFrequency=>1000;
    }

    // 两个工作树共用测试入口，先记录各自的实际结果，最后才统一断言。
    private static async Task CommitCases(string? seed=null,bool systemWait=false)
    {
        var sample=seed??new ProgramLab(FilePath("双向输入")).Home;
        int count=0;
        var failures=new List<int>();
        async Task Case(ProgramScope scope,string fault,long? ms=null)
        {
            var lab=ProgramLab.Copy(FilePath("交付-"+(++count)),sample);
            bool recovery=scope==只读恢复,partial=scope!=完整 && !recovery;
            using(var setup=lab.Queue())
            {
                if(recovery) Check((await lab.Trial(setup,trial:ProgramTrial.确认后断线)).Pending);
                if(partial) Check((await lab.Trial(setup)).Stage==最终成功);
            }
            Directory.CreateDirectory(lab.Store);
            var inputs=lab.Originals();
            var state=lab.Current();
            if(state.Length>0) File.SetLastWriteTimeUtc(lab.State,new DateTime(2025,1,1,0,0,0,DateTimeKind.Utc));
            var stamp=File.GetLastWriteTimeUtc(lab.State);
            var history=lab.All("*").ToDictionary(p=>p,File.ReadAllBytes);
            int reads=lab.All("*.read").Length,raw=lab.All("*.after.json").Length;
            int archives=lab.All("*.verified").Length;
            bool legacy=fault=="旧时钟",unsupported=legacy || fault is "计数错位" or "普通时钟";
            bool system=fault.StartsWith("系统",StringComparison.Ordinal);
            bool hook=fault.StartsWith("采样",StringComparison.Ordinal);
            int ticks=0,checks=0,after=0;
            bool permitted=true,armed=false,hit=false,blocked=false;
            var basic=new LegacyTime();
            using var stop=new CancellationTokenSource();
            var editor=lab.Workspace.Projects.Editor;
            string Temp()=>lab.One("*.state.*.tmp");
            string Held()=>lab.One("*.tmp.prior");
            bool Staged()=>lab.All("*.state.*.tmp").Length==1;
            void Inject(Action action)
            {
                hit=true;
                Task.Run(action).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            }
            // Windows 的受控句柄可能直接拒绝改写。支持写入的平台必须检出变化。
            void Alter(string file)
            {
                try { File.AppendAllText(file,"!"); }
                catch(IOException){blocked=true;throw;}
            }
            void Swap(string file)
            {
                File.Move(file,Path.Combine(lab.Home,"移出的副本"));
                File.WriteAllText(file,"替换");
            }
            var probe=new CommitClock(()=>
            {
                if(hit || !Staged() || ++ticks!=(fault=="采样三撤权"?3:2))return;
                switch(fault)
                {
                    case "采样二撤权":case "采样三撤权":Inject(()=>permitted=false);break;
                    case "采样取消":Inject(stop.Cancel);break;
                    case "采样结束":Inject(lab.Workspace.End);break;
                    case "采样原包":Inject(()=>Alter(lab.Package));break;
                    case "采样工程":Inject(()=>Alter(lab.Project));break;
                    case "采样旧原件":Inject(()=>Alter(lab.One("*.after.json")));break;
                    case "采样占位撤权":Inject(()=>{File.WriteAllText(lab.State,"后来者");permitted=false;});break;
                }
            });
            Guid task=Guid.Empty;
            bool Allowed()
            {
                if(legacy && armed && ++after==2) Inject(()=>basic.Now=ms!.Value);
                if(hit || !Staged() || ++checks!=(system?2:3))return permitted;
                switch(fault)
                {
                    case "末许可":Inject(()=>lab.Clock.Now=ms!.Value);break;
                    case "许可取消":Inject(stop.Cancel);break;
                    case "许可重开":Inject(()=>editor.Open(lab.Project));break;
                    case "许可暂存":Inject(()=>Swap(Temp()));break;
                    case "许可前态":Inject(()=>Swap(Held()));break;
                    case "许可旧登记":Inject(()=>File.WriteAllText(lab.One("*.read")+".extra.read","反证"));break;
                    case "许可新登记":Inject(()=>File.WriteAllText(lab.One("*.pending")+"."+task.ToString("N")+".extra.read","反证"));break;
                    case "许可产品库":Inject(()=>Alter(lab.Library));break;
                    case "系统撤权":Inject(()=>permitted=false);break;
                    case "系统等待":hit=true;Thread.Sleep(60500);break;
                    case "系统正常":hit=true;break;
                }
                return permitted;
            }
            TimeProvider source=legacy?basic:fault=="普通时钟"?new LegacyTime():
                fault=="计数错位"?new SplitClock():system?TimeProvider.System:hook?probe:lab.Clock;
            using var queue=new ProgrammingQueue(lab.Workspace,lab.Products,lab.Home,Allowed,source);
            bool preview=false,authorized=false,claimed=false,hundred=false;
            int sent=0,ack=0,response=0;
            ProgramOutcome? result=null;
            string report="";
            using var listener=new PointListener(fault switch
            {
                "归档前异常"=>"归档前","归档后双异常"=>"归档后",_=>"移名前"
            },()=>
            {
                armed=true;
                if(fault is not ("归档前异常" or "归档后双异常"))return;
                hit=true;
                if(fault=="归档后双异常") File.WriteAllText(Path.Combine(lab.Store,$"{task:N}.result.txt"),"占位");
                throw new IOException("合成跟踪异常");
            });
            Trace.Listeners.Add(listener);
            try
            {
                var plan=lab.Plan(queue,scope);
                preview=true;
                task=plan.TaskId;
                queue.Authorize(plan,true);
                authorized=true;
                result=await queue.RunNextAsync(stop.Token,p=>
                {
                    claimed|=p.Stage==已领取执行;
                    if(p.Stage==已发送) sent++;
                    if(p.Stage==通信确认)ack++;
                    if(p.Stage==设备响应)response++;
                    hundred|=p.Percent>=100;
                }).WaitAsync(TimeSpan.FromSeconds(systemWait?80:15));
                report=result.Report;
            }
            catch(InvalidOperationException e) when (!preview && unsupported) {report=e.Message;}
            finally {Trace.Listeners.Remove(listener);}
            // 比较内容和时间，交付以替身中出现本次任务号独立判定。
            var final=lab.Current();
            bool delivered=task!=Guid.Empty && System.Text.Encoding.UTF8.GetString(final).Contains(task.ToString());
            bool same=state.SequenceEqual(final),timeSame=File.GetLastWriteTimeUtc(lab.State)==stamp;
            string before=state.Length==0?"空":"原";
            string end=same?before:delivered?"本次":final.Length==0?"空":"外来";
            int pending=lab.All("*.pending").Length,verified=lab.All("*.verified").Length-archives;
            int rawCount=lab.All("*.after.json").Length-raw,readCount=lab.All("*.read").Length-reads;
            int notSent=lab.All("*.not-sent").Length;
            hundred|=report.Contains("100%");
            string path=Path.Combine(lab.Store,$"{task:N}.result.txt");
            bool unchanged=history.Count==lab.All("*").Length && history.All(x=>
                File.Exists(x.Key) && File.ReadAllBytes(x.Key).SequenceEqual(x.Value));
            bool reports=report.Contains("预览拒绝") && report.Contains("时钟") && unchanged;
            if(result!=null)
            {
                string export=Path.Combine(lab.Home,"结案报告.txt");
                result.Export(export);
                reports=File.ReadAllText(export)==report &&
                    File.ReadAllText(path)==(fault=="归档后双异常"?"占位":report) &&
                    report.Contains("已发送")==delivered && report.Contains("通信确认")==delivered &&
                    report.Contains("设备响应")==delivered && report.Contains("最终成功")==hundred;
            }
            // 仅撤销本例在独立副本上追加的一个测试字节，先逐字比对。
            if(hit && fault is "采样原包" or "采样工程" or "许可产品库" or "采样旧原件")
            {
                var (file,original)=fault switch
                {
                    "采样原包"=>(lab.Package,inputs[1]), "采样工程"=>(lab.Project,inputs[0]),
                    "许可产品库"=>(lab.Library,inputs[2]), _=>(lab.One("*.after.json"),history[lab.One("*.after.json")])
                };
                Check(File.ReadAllBytes(file).SequenceEqual(blocked?original:original.Append((byte)'!')));
                if(!blocked)File.WriteAllBytes(file,original);
                Console.WriteLine($"受控注入 {count:D2} · {(blocked?"句柄拒绝写入":"副本已变更并复位")}");
            }
            bool historyOk=history.Where(x=>!x.Key.EndsWith(".state") && !x.Key.EndsWith(".pending"))
                .All(x=>File.Exists(x.Key) && File.ReadAllBytes(x.Key).SequenceEqual(x.Value));
            int edits=inputs.Zip(lab.Originals()).Count(x=>!x.First.SequenceEqual(x.Second));
            var again=new ProgramLab(lab.Home,true);
            using var reopened=again.Queue();
            bool next=again.CanSubmit(),resume=again.CanPlan(只读恢复);
            bool success=ms==59999 || fault is "系统正常" or "归档后双异常";
            bool conflict=fault is "采样占位撤权" or "许可前态";
            bool wait=conflict || recovery || fault=="归档前异常";
            bool delivery=success || fault=="归档前异常";
            bool cancelled=fault is "采样取消" or "许可取消";
            var stage=success?最终成功:wait?等待人工恢复:cancelled?取消:失败;
            bool position=fault switch
            {
                "采样占位撤权"=>File.Exists(lab.State) && File.ReadAllText(lab.State)=="后来者" &&
                    File.ReadAllBytes(lab.One("*.tmp.prior")).SequenceEqual(state) &&
                    File.GetLastWriteTimeUtc(lab.One("*.tmp.prior"))==stamp,
                "许可前态"=>!File.Exists(lab.State) && File.ReadAllText(lab.One("*.tmp.prior"))=="替换" &&
                    File.ReadAllBytes(Path.Combine(lab.Home,"移出的副本")).SequenceEqual(state),
                _=>lab.All("*.tmp.prior").Length==0 && (delivery?delivered && !timeSame:same && timeSame)
            };
            bool ok=preview!=unsupported && authorized==preview && claimed==preview &&
                (unsupported?result==null && unchanged && !hit:hit && result?.Stage==stage && result.Pending==wait) &&
                delivered==delivery && sent==Bit(delivery) && ack==sent && response==sent && position &&
                pending==Bit(wait) && verified==Bit(success) && hundred==success && reports && historyOk &&
                notSent==Bit(!unsupported && !delivery && !wait) &&
                readCount==rawCount+Bit(fault is "许可旧登记" or "许可新登记") && rawCount==Bit(delivery) &&
                next==(!wait && fault!="许可旧登记") && resume==(wait && !conflict) &&
                (fault!="归档后双异常" || report.Contains("归档已生效") && report.Contains("保存失败")) &&
                reopened.Count==0 && queue.Count==0 && edits==0 && lab.Workspace.Tx==0 && !lab.All("*.tmp").Any();
            string mark=hit?"命中":!preview?"拒绝":"未触发";
            Console.WriteLine($"生效|{count:D2}|{scope}|{fault}{ms}|{mark}|{Bit(preview)}{Bit(authorized)}{Bit(claimed)}|"+
                $"{Bit(delivered)}/{sent}/{ack}/{response}|{pending}/{verified}/{notSent}|{readCount}/{rawCount}|"+
                $"{before}→{end}/{(timeSame?"同":"变")}|{Bit(hundred)}|{result?.Stage.ToString()??"预览拒绝"}|"+
                $"{Bit(resume)}/{Bit(next)}|{lab.Workspace.Tx}/{edits}|{(ok?"通过":"偏离")}");
            if(!ok)failures.Add(count);
        }

        if(systemWait)
        {
            await Case(仅参数,"系统等待");
            Check(failures.Count==0);
            return;
        }
        // 00 的两个普通时钟输入和三个第二次采样撤权输入。
        await Case(完整,"旧时钟",60000);
        await Case(只读恢复,"旧时钟",-1);
        ProgramScope[] scopes=[完整,仅参数,仅对象与关联];
        foreach(var scope in scopes)await Case(scope,"采样二撤权");
        foreach(var scope in scopes)await Case(scope,"采样三撤权");
        foreach(var scope in scopes)
            foreach(long value in new long[]{59999,60000,60001,-1})await Case(scope,"末许可",value);
        await Case(仅参数,"采样取消");
        await Case(完整,"许可取消");
        await Case(仅对象与关联,"许可重开");
        await Case(完整,"采样结束");
        await Case(完整,"采样原包");
        await Case(仅参数,"采样工程");
        await Case(仅对象与关联,"许可产品库");
        await Case(仅参数,"采样旧原件");
        await Case(仅对象与关联,"许可旧登记");
        await Case(完整,"许可新登记");
        await Case(仅参数,"许可暂存");
        await Case(仅对象与关联,"许可前态");
        await Case(仅参数,"采样占位撤权");
        await Case(仅参数,"普通时钟");
        await Case(完整,"计数错位");
        await Case(完整,"系统撤权");
        await Case(仅对象与关联,"系统正常");
        await Case(仅参数,"归档前异常");
        await Case(仅对象与关联,"归档后双异常");
        Check(count==39);
        Console.WriteLine($"M13 第五轮生效专项 {count-failures.Count}/{count}");
        Check(failures.Count==0,string.Join(",",failures));
    }
}
