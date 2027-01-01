using System.Diagnostics;
using Knx.Application;
using Knx.Core.Contracts;
using static Knx.Application.ProgramScope;
using static Knx.Application.ProgramStage;

internal static partial class Program
{
    private static async Task ArchiveCases(string? seed=null)
    {
        string sample=seed??new ProgramLab(FilePath("归档样本")).Home;
        int count=0;
        var failures=new List<int>();
        // 原始 20 项均以同一时钟、同一输入执行两种调度。不同调度不重复计数。
        async Task Case(ProgramScope scope,string point,string action,bool compare=false)
        {
            int number=++count;
            string? first=null;
            foreach(bool threaded in compare ? new[]{false,true} : new[]{true})
            {
                var folder=FilePath($"归档-{number}-{threaded}");
                var lab=compare ? ProgramLab.Copy(folder,sample) : new ProgramLab(folder);
                var editor=lab.Workspace.Projects.Editor;
                Directory.CreateDirectory(lab.Store);
                if(action=="撤销")
                {
                    editor.Apply(editor.Info(editor.Current!.Data.Name,"撤销准备"),true);
                    editor.Save();
                }
                if(action=="切换") editor.Save(Path.Combine(lab.Home,"另一工程.knxwork"));
                if(action=="切换") editor.Open(lab.Project);
                bool recovery=scope==只读恢复;
                using(var setup=lab.Queue())
                {
                    if(recovery) Check((await lab.Trial(setup,trial:ProgramTrial.确认后断线)).Pending);
                    else if(scope!=完整) Check((await lab.Trial(setup)).Stage==最终成功);
                }
                var orig=editor.Current!;
                var inputs=lab.Originals();
                var state=lab.Current();
                var stamp=File.GetLastWriteTimeUtc(lab.State);
                int archives=lab.All("*.verified").Length,raws=lab.All("*.after.json").Length;
                using var stop=new CancellationTokenSource();
                bool armed=false,hit=false,allowed=true,changedSession=false,blocked=false;
                int calls=0,sends=0;
                var elapsed=new LabTime();
                ProgrammingQueue? active=null;
                void Change()
                {
                    switch(action)
                    {
                        case "修订":editor.Apply(editor.Info(orig.Data.Name,"00归档时改变工程"),true);break;
                        case "重开":editor.Open(lab.Project);break;
                        case "结束":lab.Workspace.End();changedSession=true;break;
                        case "取消":stop.Cancel();break;
                        case "正常":break;
                        case "切换":editor.Open(Path.Combine(lab.Home,"另一工程.knxwork"));break;
                        case "关闭":editor.Close();break;
                        case "撤销":editor.Apply(editor.Undo(),true);break;
                        case "另存":editor.Save(Path.Combine(lab.Home,"另存.knxwork"));break;
                        case "同内容保存":editor.Save();break;
                        case "重建":lab.Workspace.End();Check(lab.Workspace.Open(Mode.Link,false,true));changedSession=true;break;
                        case "窗口关闭":active!.Dispose();break;
                        case "权限失效":allowed=false;break;
                        case "到期":elapsed.Now=60000;break;
                        case "并发领取":
                            using(var other=lab.Queue())
                            {
                                try {lab.Plan(other);} catch(IOException){blocked=true;}
                            }
                            break;
                        case "切换接口":
                            var port=new Port();
                            var live=new OnlineWorkspace(port,new(Transport.Usb,"模拟")){Projects=lab.Workspace.Projects};
                            try {live.Connect();}
                            catch(InvalidOperationException e) when(e.Message.Contains("编程事务")){blocked=true;}
                            finally {live.DisposeAsync().AsTask().GetAwaiter().GetResult();}
                            Check(port.Sends==0);
                            break;
                        default:throw new InvalidOperationException(action);
                    }
                }
                Exception? problem=null;
                void Inject()
                {
                    if(hit)return;
                    hit=true;
                    try
                    {
                        if(threaded) Task.Run(Change).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                        else Change();
                    }
                    catch(Exception e){problem=e;throw;}
                }
                bool last=point=="最终时钟";
                var clock=new CommitClock(()=>
                {
                    if(armed && ++calls==(point=="时钟1"?1:2)) Inject();
                });
                using var q=new ProgrammingQueue(lab.Workspace,lab.Products,lab.Home,()=>allowed,compare || last ? clock:elapsed);
                active=q;
                using var listener=new PointListener(compare?"归档前":last?"移名前":point,()=>{if(compare || last)armed=true;else Inject();});
                Trace.Listeners.Add(listener);
                ProgramOutcome outcome;
                bool hundred=false;
                try
                {
                    outcome=await lab.Trial(q,scope,token:stop.Token,step:p=>
                    {
                        if(p.Stage==已发送)sends++;
                        if(p.Percent>=100 || p.Stage==最终成功)hundred=true;
                        if(point=="回读后" && p.Stage==回读验证)Inject();
                    }).WaitAsync(TimeSpan.FromSeconds(15));
                }
                finally {Trace.Listeners.Remove(listener);}
                Check(hit && problem==null,$"{number} {point} {action} {problem} {outcome.Report}");
                bool project=!ReferenceEquals(orig,editor.Current);
                bool changed=project || changedSession;
                Check(project==(action is "修订" or "重开" or "切换" or "关闭" or "撤销" or "另存"));
                bool shouldPass=point=="归档后" || action is "正常" or "并发领取" or "切换接口";
                if(action is "并发领取" or "切换接口")Check(blocked);
                int verified=lab.All("*.verified").Length-archives;
                int raw=lab.All("*.after.json").Length-raws;
                int edits=inputs.Zip(lab.Originals()).Count(x=>!x.First.SequenceEqual(x.Second));
                var disk=File.ReadAllText(lab.One($"{outcome.TaskId:N}.result.txt"));
                Check(disk==outcome.Report);
                bool success=disk.Contains("最终成功");
                hundred|=disk.Contains("100%");
                bool rewritten=recovery && (!lab.Current().SequenceEqual(state) || File.GetLastWriteTimeUtc(lab.State)!=stamp);
                var again=new ProgramLab(lab.Home,true);
                using var empty=again.Queue();
                bool ok=verified==Bit(shouldPass) && outcome.Pending!=shouldPass &&
                    outcome.Stage==(shouldPass?最终成功:等待人工恢复) && success==shouldPass && hundred==shouldPass &&
                    lab.All("*.pending").Length==Bit(!shouldPass) && !rewritten && sends==Bit(!recovery) &&
                    raw==1 && lab.All("*.read").Length==raws+1 && lab.All("*.step").Length==(raws+1)*3 &&
                    edits==0 && lab.Workspace.Tx==0 && empty.Count==0 && again.CanPlan()==shouldPass &&
                    again.CanPlan(只读恢复)!=shouldPass && !lab.All("*.tmp").Any();
                string row=$"归档|{number:D2}|{scope}|{point}|{action}|{Bit(changed)}|{outcome.Stage}|{Bit(outcome.Pending)}|"+
                    $"{verified}|{raw}|{sends}|{Bit(rewritten)}|{Bit(hundred)}|{lab.Workspace.Tx}|{edits}|{(ok?"通过":"偏离")}";
                if(first!=null) Check(first==row,first+" / "+row);
                first=row;
                if(!ok && !failures.Contains(number))failures.Add(number);
            }
            Console.WriteLine(first);
        }
        foreach(var scope in new[]{完整,只读恢复})
            foreach(string point in new[]{"时钟1","时钟2"})
                foreach(string action in new[]{"修订","重开","结束","取消","正常"})
                    await Case(scope,point,action,true);
        if(seed==null)
        {
            foreach(var scope in new[]{完整,只读恢复})
            {
                await Case(scope,"回读后","修订");
                await Case(scope,"移名前","重开");
                await Case(scope,"移名前","取消");
                await Case(scope,"移名前","到期");
                await Case(scope,"移名前","权限失效");
                await Case(scope,"归档后","修订");
            }
            await Case(完整,"归档前","切换");
            await Case(完整,"移名前","关闭");
            await Case(完整,"移名前","撤销");
            await Case(完整,"归档前","另存");
            await Case(完整,"归档前","同内容保存");
            await Case(只读恢复,"移名前","重建");
            await Case(只读恢复,"移名前","窗口关闭");
            await Case(完整,"移名前","切换接口");
            await Case(完整,"移名前","并发领取");
            await Case(仅参数,"历史核验","修订");
            await Case(仅对象与关联,"移名前","结束");
            await Case(仅参数,"移名前","正常");
            await Case(仅对象与关联,"移名前","正常");
            await Case(完整,"最终时钟","重开");
            await Case(只读恢复,"最终时钟","结束");
            await Case(完整,"最终时钟","权限失效");
            await RaceArchive(sample);
            count++;
        }
        Check(count==(seed==null?49:20));
        Console.WriteLine($"M13-F03 归档专项 {count-failures.Count}/{count}，同步及另派任务原20组逐行一致");
        Check(failures.Count==0,string.Join(",",failures));
    }
    // 只计一个竞争用例。两个线程同时从最终时钟处放行，不要求指定一方必胜。
    private static async Task RaceArchive(string sample)
    {
        int wins=0;
        for(int run=0;run<8;run++)
        {
            var lab=ProgramLab.Copy(FilePath("交界-"+run),sample);
            var editor=lab.Workspace.Projects.Editor;
            var draft=editor.Info(editor.Current!.Data.Name,"归档竞争");
            var inputs=lab.Originals();
            using var barrier=new Barrier(2);
            bool armed=false;
            int calls=0;
            using var listener=new PointListener("移名前",()=>armed=true);
            void Meet()=>Check(barrier.SignalAndWait(TimeSpan.FromSeconds(8)),"归档竞争超时");
            var clock=new CommitClock(()=>{if(armed && ++calls==2)Meet();});
            using var q=new ProgrammingQueue(lab.Workspace,lab.Products,lab.Home,()=>true,clock);
            var edit=Task.Factory.StartNew(()=>
            {
                Meet();
                editor.Apply(draft,true);
                return lab.All("*.verified").Length==1;
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            Trace.Listeners.Add(listener);
            ProgramOutcome result;
            try {result=await lab.Trial(q).WaitAsync(TimeSpan.FromSeconds(15));}
            finally {Trace.Listeners.Remove(listener);}
            bool committed=await edit.WaitAsync(TimeSpan.FromSeconds(10));
            wins+=Bit(committed);
            Check(editor.Dirty && result.Pending!=committed && result.Stage==(committed?最终成功:等待人工恢复) &&
                result.Report.Contains("100%")==committed && result.Report.Contains("已发送") &&
                lab.All("*.verified").Length==Bit(committed) && lab.All("*.pending").Length==Bit(!committed) &&
                lab.All("*.after.json").Length==1 && lab.All("*.read").Length==1 && lab.Workspace.Tx==0 &&
                inputs.Zip(lab.Originals()).All(x=>x.First.SequenceEqual(x.Second)),result.Report);
        }
        Console.WriteLine($"F03 竞争 49 · 8/8 · 归档先 {wins} · 变更先 {8-wins} · 反序 0 · 重发 0 · 实发 0 · 污染 0");
    }
}
