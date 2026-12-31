using System.Diagnostics;
using Knx.Application;
using static Knx.Application.ProgramScope;
using static Knx.Application.ProgramStage;

internal static partial class Program
{
    // 仅使用合成工程的临时副本。旧树只加入测试入口和本文件，所有结果打印完再统一断言。
    private static async Task CompletionCases(string? seed=null,bool system=false)
    {
        string sample=seed??new ProgramLab(FilePath("结案输入")).Home;
        int count=0;
        var failures=new List<int>();
        async Task Case(ProgramScope scope,string fault,long? now=null)
        {
            var lab=ProgramLab.Copy(FilePath("结案-"+(++count)),sample);
            bool recovery=scope==只读恢复;
            using(var setup=lab.Queue())
            {
                if(recovery) Check((await lab.Trial(setup,trial:ProgramTrial.确认后断线)).Pending);
                else if(scope!=完整) Check((await lab.Trial(setup)).Stage==最终成功);
            }
            var inputs=lab.Originals();
            var state=lab.Current();
            var stamp=File.GetLastWriteTimeUtc(lab.State);
            Directory.CreateDirectory(lab.Store);
            var history=lab.All("*.verified").ToDictionary(x=>x,File.ReadAllBytes);
            int originals=lab.All("*.after.json").Length;
            var editor=lab.Workspace.Projects.Editor;
            using var cancel=new CancellationTokenSource();
            bool armed=false,hit=false,permitted=true,observed=false;
            int sends=0;
            string point=fault switch
            {
                "正常" or "归档后跟踪" or "报告占位"=>"归档后",
                "归档前跟踪"=>"归档前",
                _=>"移名前"
            };
            void Change(Action action)
            {
                Task.Run(action).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                hit=true;
            }
            bool Allowed()
            {
                if(armed && !hit)
                {
                    if(now.HasValue && (fault!="复核内" || observed)) Change(()=>lab.Clock.Now=now.Value);
                    if(fault=="系统等待") { Thread.Sleep(60500); hit=true; }
                    if(fault=="许可内取消") Change(cancel.Cancel);
                    if(fault=="许可内重开") Change(()=>editor.Open(lab.Project));
                }
                observed|=armed;
                return permitted;
            }
            var clock=new CommitClock(()=>
            {
                if(!observed || hit)return;
                switch(fault)
                {
                    case "时钟撤权":Change(()=>permitted=false);break;
                    case "时钟取消":Change(cancel.Cancel);break;
                    case "时钟重开":Change(()=>editor.Open(lab.Project));break;
                    case "时钟结束":Change(lab.Workspace.End);break;
                    case "时钟反证":Change(()=>File.WriteAllText(Path.Combine(lab.Store,
                        Path.GetFileNameWithoutExtension(lab.One("*.read"))+".extra.read"),"异常"));break;
                }
            });
            TimeProvider? source=system ? null : fault.StartsWith("时钟",StringComparison.Ordinal)?clock:lab.Clock;
            using var q=new ProgrammingQueue(lab.Workspace,lab.Products,lab.Home,Allowed,source);
            var plan=lab.Plan(q,scope);
            q.Authorize(plan,true);
            string path=Path.Combine(lab.Store,$"{plan.TaskId:N}.result.txt");
            using var listener=new PointListener(point,()=>
            {
                armed=true;
                if(point=="移名前")return;
                hit=true;
                if(fault=="报告占位")File.WriteAllText(path,"保留原文件");
                if(fault.EndsWith("跟踪",StringComparison.Ordinal))throw new IOException("合成跟踪故障");
            });
            Trace.Listeners.Add(listener);
            ProgramOutcome outcome;
            try
            {
                outcome=await q.RunNextAsync(cancel.Token,p=>{if(p.Stage==已发送)sends++;})
                    .WaitAsync(TimeSpan.FromSeconds(system?80:15));
            }
            finally {Trace.Listeners.Remove(listener);}
            bool success=point=="归档后" || now==59999;
            bool warning=fault is "归档后跟踪" or "报告占位";
            string export=Path.Combine(lab.Home,"导出.txt");
            outcome.Export(export);
            var reopened=new ProgramLab(lab.Home,true);
            using var empty=reopened.Queue();
            int pending=lab.All("*.pending").Length,verified=lab.All("*.verified").Length-history.Count;
            int raw=lab.All("*.after.json").Length-originals,reads=lab.All("*.read").Length-originals;
            bool next=reopened.CanSubmit(),resume=reopened.CanPlan(只读恢复);
            bool hundred=outcome.Report.Contains("100%");
            bool warn=outcome.Report.Contains("警告");
            bool changed=recovery && (!lab.Current().SequenceEqual(state) || File.GetLastWriteTimeUtc(lab.State)!=stamp);
            int edits=inputs.Zip(lab.Originals()).Count(p=>!p.First.SequenceEqual(p.Second));
            bool ok=armed && hit && outcome.Pending!=success && pending==Bit(!success) && verified==Bit(success) &&
                outcome.Stage==(success?最终成功:等待人工恢复) && hundred==success && warn==warning &&
                outcome.Report.Contains("最终成功")==success && outcome.Report.Contains("结果未知")!=success &&
                File.ReadAllText(export)==outcome.Report && File.ReadAllText(path)==(fault=="报告占位"?"保留原文件":outcome.Report) &&
                raw==1 && reads==(fault=="时钟反证"?2:1) && history.All(k=>File.ReadAllBytes(k.Key).SequenceEqual(k.Value)) &&
                empty.Count==0 && q.Count==0 && next==success && resume==(!success && fault!="时钟反证") &&
                sends==Bit(!recovery) && !changed && edits==0 && lab.Workspace.Tx==0 && !lab.All("*.tmp").Any();
            Console.WriteLine($"结案|{count:D2}|{scope}|{fault}{now}|{outcome.Stage}|{Bit(outcome.Pending)}|{pending}|{verified}|"+
                $"{Bit(hundred)}|{Bit(warn)}|{reads}/{raw}|{sends}|{Bit(changed)}|{Bit(next)}/{Bit(resume)}|{edits}|{lab.Workspace.Tx}|{(ok?"通过":"偏离")}");
            if(!ok)failures.Add(count);
        }

        ProgramScope[] both=[完整,只读恢复];
        if(system)
        {
            foreach(var scope in both)await Case(scope,"系统等待");
            Check(count==2 && failures.Count==0);
            return;
        }
        foreach(var scope in both)
            foreach(long ms in new long[]{59999,60000,60001,-1})await Case(scope,"许可内",ms);
        foreach(string fault in new[]{"正常","归档后跟踪"})
            foreach(var scope in both)await Case(scope,fault);
        if(seed==null)
        {
            foreach(var scope in both)
                foreach(var fault in new[]{"时钟撤权","归档前跟踪","报告占位"})await Case(scope,fault);
            await Case(完整,"许可内取消");
            await Case(只读恢复,"许可内重开");
            await Case(完整,"时钟取消");
            await Case(只读恢复,"时钟重开");
            await Case(仅参数,"时钟结束");
            await Case(完整,"时钟反证");
            await Case(仅参数,"许可内",59999);
            await Case(仅对象与关联,"许可内",60000);
            await Case(仅参数,"归档后跟踪");
            await Case(仅对象与关联,"归档后跟踪");
            await Case(完整,"复核内",60000);
            await Case(只读恢复,"复核内",-1);
        }
        Check(count==(seed==null?30:12));
        Console.WriteLine($"M13 第四轮结案专项 {count-failures.Count}/{count}");
        Check(failures.Count==0,string.Join(",",failures));
    }
}
