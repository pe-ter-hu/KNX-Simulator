using System.Text;
using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Application.ProgramStage;
using static Knx.Application.ProgrammingFiles;

namespace Knx.Application;

public sealed record ProgramProgress(Guid TaskId,ProgramStage Stage,int Percent,string Detail);
public sealed record ProgramOutcome(Guid TaskId,ProgramStage Stage,bool Pending,string Report)
{
    public void Export(string path)=>ExportReports(path,[Report]);
    public static void ExportReports(string path,IEnumerable<string> reports)
    {
        if (!string.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅导出到新 TXT 文件。");
        WriteNew(path,Encoding.UTF8.GetBytes(string.Join("\n\n",reports)));
    }
}

// 没有 ILinkProvider、帧许可或物理服务。一个窗口一个会话，离开窗口即作废未领取任务。
public sealed class ProgrammingQueue(OfflineWorkspace workspace,string products,string root,
    Func<bool> allowed,TimeProvider? clock=null) : IDisposable
{
    private readonly ProjectSession _projects=workspace.Projects;
    private readonly string _folder=Path.GetFullPath(root);
    private readonly Lock _gate=new();
    private readonly Queue<ProgrammingPlan> _waiting=new();
    private readonly CancellationTokenSource _end=new();
    private bool _running;
    public Guid Session { get; }=Guid.NewGuid();
    public int Count { get { lock(_gate) return _waiting.Count; } }
    private ProjectEditor Editor=>_projects.Editor;

    private void CheckSession(long revision,long port)
    {
        if (!allowed()) throw new InvalidOperationException("离线工作区不可用或会话已变化。");
        CheckContext(revision,port);
    }

    private void CheckContext(long revision,long port)
    {
        if (_end.IsCancellationRequested || workspace.SessionRevision!=revision ||
            workspace.Current?.Mode==Mode.BusMonitor || _projects.OfflineRevision!=port)
            throw new InvalidOperationException("非离线、独占、窗口关闭或接口会话已变化。");
    }

    private string Stamp(CheckedProject snapshot)
    {
        if (Editor.Dirty || !ReferenceEquals(Editor.Current,snapshot) || Editor.FileName is not {} path)
            throw new InvalidOperationException("需保存工程，变更后请重新预览。");
        // 仅与打开或保存时受检的原件摘要比较。不能因磁盘被替换为旧格式而触发迁移备份。
        using var file=File.OpenRead(path);
        if (file.Length is <=0 or >32*1024*1024) throw new InvalidDataException("磁盘工程长度异常。");
        string stamp=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
        if (stamp!=Editor.SavedStamp || !ReferenceEquals(Editor.Current,snapshot))
            throw new InvalidDataException("磁盘工程已变化。");
        return stamp;
    }

    public ProgramTarget Fixture(Guid device)
    {
        var project=Editor.Current ?? throw new InvalidOperationException("请打开工程。");
        var db=ProductLibrary.Open(products);
        var pin=db.Binding(project,device) ?? throw new InvalidOperationException("缺少固定产品引用。");
        var product=db.Entries.Single(x=>x.Key==pin.Key && x.Fingerprint==pin.Fingerprint);
        var review=new AddressReview(project,device,pin.Key);
        review.Parse(review.Original);
        if (review.Imported || product.Limit!="" || string.IsNullOrWhiteSpace(product.OrderNumber))
            throw new InvalidOperationException("来源、型号或支持范围不足。");
        return new(project.Data.Id,device,"SIM-"+device.ToString("N"),review.Original,pin.Key,
            product.OrderNumber,pin.Fingerprint,product.Digest);
    }

    private ManagementJournal Journal(Guid id,AddressReview review,ProgramTarget target,bool recovery)
    {
        ushort address=review.Snapshot.Address(review.Device);
        return new(_folder,new JournalTarget(id,Session,review,target.Identity,"M13-SIM",address,address,recovery,Wire:false,Programming:true));
    }

    private string DeviceFile(ProgramTarget target)=>Path.Combine(_folder,"Programming-Sim",target.Identity+".state");

    private (ProgramState? State,string Seal) Previous(ManagementJournal journal,ProgramTarget target,ProgramPins? pins=null)
    {
        string path=DeviceFile(target);
        ProgramState? state=null;
        if (File.Exists(path))
        {
            pins?.Hold(path,true);
            state=Decode<ProgramState>(Read(path));
        }
        if (state!=null && state.Target!=target) throw new InvalidDataException("替身状态与当前身份或固定版本不符。");
        return (state,journal.CheckPrevious(state,pins));
    }

    public ProgrammingPlan Preview(Guid device,string package,IReadOnlyList<ProgramTarget> candidates,
        ProgramScope scope,ProgramTrial trial=ProgramTrial.正常)
    {
        var created=DateTimeOffset.UtcNow;
        var deadline=ManagementDeadline.ForProgramming(clock);
        long version=_projects.ProgrammingVersion;
        long revision=workspace.SessionRevision,port=_projects.OfflineRevision;
        CheckSession(revision,port);
        var snapshot=Editor.Current ?? throw new InvalidOperationException("未打开工程。");
        var stamp=Stamp(snapshot);
        var target=Fixture(device);
        if (!Enum.IsDefined(scope) || !Enum.IsDefined(trial))
            throw new InvalidOperationException("操作范围或演练场景未定义。");
        if (candidates is not [var single] || single==null)
            throw new InvalidOperationException("要求唯一的离线目标。");
        if (single!=target)
        {
            string issue=single.Identity!=target.Identity || single.Device!=target.Device || single.Project!=target.Project
                ? "身份或工程" : single.Address!=target.Address ? "物理地址" : single.Product!=target.Product
                ? "厂家、硬件、型号、应用或版本" : "订货号、固定指纹或原包";
            throw new InvalidOperationException($"目标{issue}不符。");
        }
        var review=new AddressReview(snapshot,device,target.Product);
        var draft=DeviceDraft.Open(snapshot,review.Device,ProductLibrary.Open(products),package);
        if (draft.Sheet.Product.Fingerprint!=target.Fingerprint || draft.Sheet.Product.Digest!=target.Digest)
            throw new InvalidDataException("原包与固定版本不符。");
        var image=ProgramImage.Build(draft,snapshot);
        var id=Guid.NewGuid();
        bool recovery=scope==ProgramScope.只读恢复;
        using var journal=Journal(id,review,target,recovery);
        journal.Open();
        ProgramIntent intent;
        if (recovery)
        {
            intent=journal.ReadProgram();
            CheckHistory(journal,intent);
            journal.CheckReadings(intent,false);
            if (trial!=ProgramTrial.正常 || intent.Target!=target || intent.ProjectStamp!=stamp ||
                !Encode(intent.Expected).AsSpan().SequenceEqual(Encode(image)))
                throw new InvalidDataException("恢复须核对原工程、计划和目标，不允许注入故障或重写。");
        }
        else
        {
            var (before,seal)=Previous(journal,target);
            intent=new(2,id,Session,stamp,scope,trial,target,before,image.Select(before?.Image,scope),seal);
        }
        _=Encode(intent);
        CheckSession(revision,port);
        return new(this,id,draft,review,intent,revision,port,deadline,created,journal.PendingSeal,
            recovery || intent.Before==null ? null : File.GetLastWriteTimeUtc(DeviceFile(target)),version);
    }

    private void Validate(ProgrammingPlan plan,CancellationToken token)
    {
        CheckSession(plan.Revision,plan.InterfaceRevision);
        ValidateBound(plan,token);
    }

    private void ValidateBound(ProgrammingPlan plan,CancellationToken token,ProgramPins? pins=null)
    {
        VerifyMaterials(plan,pins);
        plan.Deadline.Check(token);
    }

    private void VerifyMaterials(ProgrammingPlan plan,ProgramPins? pins=null)
    {
        var snapshot=plan.Review.Snapshot;
        pins?.Hold(Editor.FileName??throw new InvalidOperationException("未打开工程。"));
        pins?.Hold(plan.Draft.PackagePath);
        pins?.Hold(Path.Combine(products,"products.json"));
        plan.Draft.VerifyCurrent(Editor.Current);
        if (Stamp(snapshot)!=plan.Intent.ProjectStamp || Fixture(plan.Target.Device)!=plan.Target)
            throw new InvalidOperationException("工程、来源或目标变化。");
        CheckContext(plan.Revision,plan.InterfaceRevision);
        if (_projects.ProgrammingVersion!=plan.ContextVersion)
            throw new InvalidOperationException("预览后工程或会话变化。");
    }

    private static void CheckHistory(ManagementJournal journal,ProgramIntent intent,ProgramPins? pins=null)
    {
        if (journal.CheckPrevious(intent.Before,pins)!=intent.PreviousSeal)
            throw new InvalidDataException("已归档历史与授权时不符。");
    }

    private static void CheckPending(ManagementJournal journal,ProgrammingPlan plan)
    {
        journal.Verify();
        if (plan.Recovery && journal.PendingSeal!=plan.PendingSeal ||
            !Encode(journal.ReadProgram()).AsSpan().SequenceEqual(Encode(plan.Intent)))
            throw new InvalidDataException("原未决任务或回读历史已变化。");
        CheckHistory(journal,plan.Intent);
        journal.CheckReadings(plan.Intent,false);
    }

    private ProgramState? CheckBaseline(ManagementJournal journal,ProgrammingPlan plan,ProgramPins? pins=null)
    {
        var (prior,seal)=Previous(journal,plan.Target,pins);
        if (seal!=plan.Intent.PreviousSeal || !Encode(prior).AsSpan().SequenceEqual(Encode(plan.Intent.Before)) ||
            prior!=null && File.GetLastWriteTimeUtc(DeviceFile(plan.Target))!=plan.PriorWrite)
            throw new InvalidDataException("替身基线变化，请重新预览。");
        return prior;
    }

    // 保留原文件租约。最后一次外部回调之后重新核对所有绑定材料，此后不再取外部许可。
    private ManagementDeadline.Sample CheckCommit(ManagementJournal journal,ProgrammingPlan plan,
        CancellationToken token,bool archive)
    {
        plan.Deadline.Check(token);
        var sample=plan.Deadline.CheckProgramming(()=>CheckSession(plan.Revision,plan.InterfaceRevision),token);
        VerifyMaterials(plan);
        journal.Verify();
        CheckHistory(journal,plan.Intent);
        journal.CheckReadings(plan.Intent,archive);
        return sample;
    }

    private static void VerifyPrior(string held,ProgrammingPlan plan)
    {
        var info=new FileInfo(held);
        if (!info.Exists || info.IsReadOnly || info.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            info.LastWriteTimeUtc!=plan.PriorWrite || !Read(held).AsSpan().SequenceEqual(Encode(plan.Intent.Before)))
            throw new InvalidDataException("移交前态已被替换，停止交付。");
    }

    // 所有队列在同一目标租约内操作。先移走并验证实际前态，发布只用不覆盖的同目录移名。
    // 即便有外部文件抢占空位也不能覆盖。调用移名后无法证明未生效的失败一律保留未决。
    private void Publish(ManagementJournal journal,ProgrammingPlan plan,byte[] bytes,CancellationToken token,
        ref bool uncertain)
    {
        string device=DeviceFile(plan.Target);
        string temp=device+"."+plan.TaskId.ToString("N")+".tmp";
        string held=temp+".prior";
        bool own=false,detached=false,published=false;
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                own=true;
                output.Write(bytes);
                output.Flush(true);
            }
            // allowed 是外部回调。它必须在本轮最终材料核验之前返回。
            CheckSession(plan.Revision,plan.InterfaceRevision);
            using var pins=new ProgramPins();
            pins.Hold(temp,true);
            ValidateBound(plan,token,pins);
            journal.ProtectIntent(pins);
            journal.CheckReadings(plan.Intent,false,pins);
            var before=CheckBaseline(journal,plan,pins);
            if (before!=null)
            {
                if (new FileInfo(device).IsReadOnly) throw new IOException("替身状态只读，停止交付。");
                File.Move(device,held);
                detached=true;
            }
            var sample=CheckCommit(journal,plan,token,archive:false);
            if (detached) VerifyPrior(held,plan);
            if (File.GetAttributes(temp).HasFlag(FileAttributes.ReparsePoint) || !Read(temp).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("交付暂存已变化。");
            if (File.Exists(device) || Directory.Exists(device))
                throw new IOException("替身位置已被占用，禁止覆盖。");
            _projects.CommitProgramming(plan,token,temp,device,sample,ref uncertain);
            published=true;
            own=false;
            if (detached) File.Delete(held);
        }
        finally
        {
            try
            {
                if (detached && !published)
                {
                    // 只复位原来的目录项，绝不重写文件或覆盖后来者。
                    try { VerifyPrior(held,plan); File.Move(held,device,overwrite:false); }
                    catch { uncertain=true; throw; }
                }
            }
            finally { if (own) File.Delete(temp); }
        }
    }

    public void Authorize(ProgrammingPlan plan,bool confirmed,CancellationToken token=default)
    {
        if (!ReferenceEquals(plan.Owner,this) || !plan.Permit.Consume() || !confirmed)
            throw new InvalidOperationException("未确认、跨窗口或许可已使用。");
        Validate(plan,_end.Token);
        lock(_gate)
        {
            if (_running || _waiting.Count>=16 || _waiting.Any(p=>p.Target.Identity==plan.Target.Identity))
                throw new InvalidOperationException("执行中、队列已满或重复目标。");
            _end.Token.ThrowIfCancellationRequested();
            token.ThrowIfCancellationRequested();
            plan.Authorized=DateTimeOffset.UtcNow;
            _waiting.Enqueue(plan);
        }
    }

    public ProgrammingPlan[] Waiting { get { lock(_gate) return _waiting.ToArray(); } }
    public ProgramOutcome[] CancelWaiting()
    {
        lock(_gate)
        {
            var results=_waiting.Select(p=>new ProgramOutcome(p.TaskId,取消,p.Recovery,
                p.History+$"{DateTimeOffset.UtcNow:O} · 取消 · 未领取，授权作废。")).ToArray();
            _waiting.Clear();
            return results;
        }
    }

    public async Task<ProgramOutcome> RunNextAsync(CancellationToken token=default,Action<ProgramProgress>? progress=null)
    {
        ProgrammingPlan plan;
        lock(_gate)
        {
            if (_running || _waiting.Count==0) throw new InvalidOperationException("正在执行或没有已授权的任务。");
            _running=true;
            plan=_waiting.Dequeue();
        }
        try
        {
            using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(_end.Token,token);
            return await Task.Run(()=>Execute(plan,lifetime.Token,progress)).ConfigureAwait(false);
        }
        finally { lock(_gate) _running=false; }
    }

    private async Task<ProgramOutcome> Execute(ProgrammingPlan plan,CancellationToken token,Action<ProgramProgress>? progress)
    {
        var intent=plan.Intent;
        var log=new StringBuilder(plan.History);
        bool claimed=false,submitted=false,prepared=false,archiveAttempted=false,committed=false;
        using var journal=Journal(plan.TaskId,plan.Review,plan.Target,plan.Recovery);
        void Note(ProgramStage stage,int percent,string detail="")
        {
            log.AppendLine($"{DateTimeOffset.UtcNow:O} · 离线 · {stage} · {percent}% {detail}");
            progress?.Invoke(new(plan.TaskId,stage,percent,detail));
        }
        ProgramOutcome Finish(ProgramStage state,string reason)
        {
            log.AppendLine($"{DateTimeOffset.UtcNow:O} · 离线 · {state} · {reason}");
            try
            {
                var path=Path.Combine(_folder,"Programming-Sim",plan.TaskId.ToString("N")+".result.txt");
                WriteNew(path,Encoding.UTF8.GetBytes(log.ToString()));
            }
            catch (Exception ex)
            {
                log.AppendLine($"警告 · 附加执行报告保存失败，请手动导出。{ex.GetType().Name}");
            }
            return new(plan.TaskId,state,!committed && journal.Pending,log.ToString());
        }
        string device=DeviceFile(plan.Target);
        try
        {
            progress?.Invoke(new(plan.TaskId,任务已创建,0,plan.Created.ToString("O")));
            progress?.Invoke(new(plan.TaskId,预检通过,5,plan.Checked.ToString("O")));
            progress?.Invoke(new(plan.TaskId,用户已授权,10,plan.Authorized.ToString("O")));
            _projects.ClaimProgramming(plan.InterfaceRevision);
            claimed=true;
            Validate(plan,token);
            journal.Open();
            if (!plan.Recovery && intent.Trial==ProgramTrial.领取前失败) throw new IOException("替身拒绝领取。");
            Note(已领取执行,20,plan.Recovery?"只读核对，禁止重写":"仅本机演练");
            if (plan.Recovery)
            {
                CheckPending(journal,plan);
            }
            else
            {
                Validate(plan,token);
                journal.PrepareProgram(intent);
                prepared=true;
                await Task.Delay(80,token);
                var prior=CheckBaseline(journal,plan);
                // 替身从上一次实际文件应用选定范围。最终回读独立对照预检时冻结的全量清单。
                var selected=intent.Scope switch
                {
                    ProgramScope.完整=>intent.Expected,
                    ProgramScope.仅参数=>prior!.Image with { Parameters=intent.Expected.Parameters },
                    ProgramScope.仅对象与关联=>prior!.Image with { Objects=intent.Expected.Objects },
                    _=>throw new InvalidOperationException("不支持的替身操作。")
                };
                var state=new ProgramState(intent.Operation,intent.Session,plan.Target,selected);
                if (intent.Trial==ProgramTrial.回读不一致)
                    state=state with {Image=selected with {Application="模拟损坏"}};
                Publish(journal,plan,Encode(state),token,ref submitted);
                Note(已发送,45,"替身文件，真实发送 0");
                await Task.Delay(80,token);
                Note(通信确认,60,"仅模拟交付确认，不能结案");
                if (intent.Trial==ProgramTrial.确认后断线) throw new IOException("模拟断线。");
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);
                wait.CancelAfter(TimeSpan.FromSeconds(2));
                try { await Task.Delay(intent.Trial==ProgramTrial.响应超时 ? Timeout.Infinite : 80,wait.Token); }
                catch(OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("模拟响应超时。"); }
                Note(设备响应,75,"替身应答，待独立核对");
            }
            Validate(plan,token);
            CheckPending(journal,plan);
            plan.Deadline.Check(token);
            byte[] raw=journal.ObserveProgram(device);
            Note(回读验证,90,$"替身原件 SHA256 {Hash(raw)} · 原任务 {intent.Operation}");
            if (!raw.AsSpan().SequenceEqual(Encode(intent.Result)))
                throw new InvalidDataException("回读任务、身份或清单不一致。");
            using (var pins=new ProgramPins())
            {
                journal.Archive("verified",log.ToString(),()=>
                {
                    System.Diagnostics.Trace.WriteLine("M13 归档前");
                    CheckSession(plan.Revision,plan.InterfaceRevision);
                    ValidateBound(plan,token,pins);
                    journal.ProtectIntent(pins,archive:true);
                    CheckHistory(journal,intent,pins);
                    journal.CheckReadings(intent,true,pins);
                    pins.Hold(device);
                    if (!Read(device).AsSpan().SequenceEqual(raw)) throw new InvalidDataException("回读后替身状态变化。");
                    CheckContext(plan.Revision,plan.InterfaceRevision);
                    plan.Deadline.Check(token);
                    System.Diagnostics.Trace.WriteLine("M13 移名前");
                    plan.Deadline.Check(token);
                },(pending,verified)=>
                {
                    var sample=CheckCommit(journal,plan,token,archive:true);
                    if (!Read(device).AsSpan().SequenceEqual(raw)) throw new InvalidDataException("归档前替身状态变化。");
                    _projects.CommitProgramming(plan,token,pending,verified,sample,ref archiveAttempted);
                    committed=true; // 不覆盖移名已成功，附加输出不能改变事务结论。
                });
            }
            System.Diagnostics.Trace.WriteLine("M13 归档后");
            return Finish(最终成功,"100% · 离线回读一致，未写实物或工程。");
        }
        catch(Exception ex) when (committed)
        {
            log.AppendLine($"警告 · 归档已生效，附加跟踪或清理异常。{ex.GetType().Name}");
            return Finish(最终成功,"100% · 离线回读一致，未写实物或工程。");
        }
        catch(Exception ex)
        {
            if (submitted || archiveAttempted || plan.Recovery && journal.Pending)
            {
                log.AppendLine($"{DateTimeOffset.UtcNow:O} · {结果未知} · {ex.Message} · 禁止自动重试。");
                return Finish(等待人工恢复,ex is OperationCanceledException
                    ? "执行已取消，结果未知。保留证据，只能人工只读核对。" : "保留证据，只能人工只读核对。");
            }
            if (prepared)
            {
                log.AppendLine($"交付前{(ex is OperationCanceledException ? 取消 : 失败)} · 未交付 · {ex.Message}");
                try { journal.Archive("not-sent",log.ToString()); }
                catch(Exception failure) { return Finish(等待人工恢复,failure.Message); }
            }
            return Finish(journal.Pending ? 等待人工恢复 : ex is OperationCanceledException ? 取消 : 失败,ex.Message);
        }
        finally { if (claimed) _projects.ReleaseProgramming(); }
    }

    public void Dispose()
    {
        _end.Cancel();
        CancelWaiting();
    }
}
