using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Core.Contracts.ManagementService;
using static Knx.Application.DiagnosticState;

namespace Knx.Application;

public sealed partial class OnlineWorkspace
{
    private ManagementReplies? _managementReplies;
    private long _managementGeneration;
    private bool _managementEnabled;
    private CancellationTokenSource? _activeManagement;
    public TimeProvider ManagementTime { get; init; } = TimeProvider.System;
    public string ManagementFolder { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNX-Simulator");
    private string ProductsFolder => Path.Combine(ManagementFolder,"Products");

    // 只启用纯内存替身，生产适配器没有开关可获取管理许可。
    public void EnableManagementSimulation(bool enabled)
    {
        CancellationTokenSource? old;
        lock (_state)
        {
            _managementEnabled=enabled;
            ++_managementGeneration;
            old=_activeManagement;
        }
        try { old?.Cancel(); } catch (ObjectDisposedException) { }
    }

    // 仅在 _dispatch 下访问。每个已领取请求保留一份证据，直到整个事务结束。
    // 重复不增加存储量。任何不同的同源应答都锁定冲突，后续正常应答不能覆盖。
    private sealed class ManagementReplies(LinkStream link,ushort local)
    {
        private readonly Dictionary<ManagementRequest,ManagementReply?> _seen=new();
        private ManagementRequest? _current;
        private TaskCompletionSource? _batch;
        private string? _conflict;

        public void Begin(ManagementRequest request,TaskCompletionSource batch)
        {
            _seen.Add(request,null);
            _current=request;
            _batch=batch;
        }

        public void Accept(LinkStream stream,LinkInput input)
        {
            if (!ReferenceEquals(link,stream) || _conflict!=null) return;
            if (input.BatchEnd is {} end)
            {
                if (end==_current && _seen[end]!=null) _batch!.TrySetResult();
                return;
            }
            if (input.Reply is not {} reply || reply.Source!=reply.Request.Address ||
                reply.Recipient!=local || !_seen.TryGetValue(reply.Request,out var first)) return;
            if (first==null) _seen[reply.Request]=reply;
            else if (first!=reply)
            {
                static string Describe(ManagementReply r) =>
                    $"身份 {r.Identity} 数量 {r.Responders} 完整 {r.Complete} 编程 {r.Programming} 空闲 {r.Vacant}";
                _conflict=$"步骤 {reply.Request.Phase} {reply.Request.Service} {reply.Source:X4} 应答冲突 · "+
                    $"{Describe(first)} / {Describe(reply)}";
                _batch?.TrySetResult();
            }
        }

        public void Check()
        {
            if (_conflict!=null) throw new InvalidOperationException(_conflict);
        }

        public ManagementReply Read(ManagementRequest request)
        {
            Check();
            return _seen[request] ?? throw new InvalidDataException("缺少本次应答。");
        }
    }

    private static ManagementService[] Required(ManagementAction action) => action switch
    {
        ManagementAction.核对目标 or ManagementAction.范围扫描 => [个体检查],
        ManagementAction.模拟改址 => [编程识别,地址占用,地址写入,身份回读],
        ManagementAction.只读恢复 => [身份回读,地址占用],
        _ => throw new InvalidOperationException("未知操作。")
    };

    private void ValidateSession(ManagementPlan plan)
    {
        lock (_state)
        {
            if (!_managementEnabled || _closing || plan.Generation!=_managementGeneration ||
                !ReferenceEquals(plan.Owner,this) || !ReferenceEquals(_adapter,plan.Adapter) ||
                !ReferenceEquals(_stream,plan.Link) || !ReferenceEquals(Current,plan.Link.Session) ||
                !ReferenceEquals(plan.Profile,plan.Adapter.Profile) ||
                plan.Link.Lifetime.IsCancellationRequested || plan.Lost!=plan.Link.Dropped ||
                plan.ReplyLoss!=plan.Link.ManagementLoss)
                throw new InvalidOperationException("管理停用、会话、能力或输入完整性变化。");
        }
        if (!ReferenceEquals(Projects.Editor.Current,plan.Review.Snapshot))
            throw new InvalidOperationException("工程已变化，请重新预览。");
    }

    private void ValidateProduct(ManagementPlan plan)
    {
        if (ProductLibrary.Open(ProductsFolder).Binding(plan.Review.Snapshot,plan.Review.Device.Id)!=plan.Pin)
            throw new InvalidOperationException("产品固定引用发生变化。");
    }

    public ManagementPlan PreviewManagement(Guid device,string identity,ManagementAction action,string destination)
    {
        var snapshot=Projects.Editor.Current ?? throw new InvalidOperationException("缺少当前工程。");
        var pin=ProductLibrary.Open(ProductsFolder).Binding(snapshot,device);
        var review=new AddressReview(snapshot,device,pin?.Key);
        int old=review.Parse(review.Original);
        int number=review.Parse(destination);
        if (action==ManagementAction.核对目标)
        {
            if(number!=old) throw new InvalidOperationException("核对地址不一致。");
        }
        else if(action==ManagementAction.范围扫描)
        {
            if(number<old) throw new InvalidOperationException("扫描范围不能倒置。");
        }
        else
        {
            review.CheckDestination(number);
            if (pin!=null || review.Imported || review.ExpectedProduct!=null || review.Device.Model!="")
                throw new InvalidOperationException("模拟替身不能核实该产品或导入依据。");
        }
        ushort original=snapshot.Address(review.Device);
        ushort target=(ushort)((original & 0xff00) | number);
        lock (_state)
        {
            if (!_managementEnabled || _closing || _stream is not {} link || _adapter is not IManagementFixture adapter ||
                Current is not {Origin:Origin.Online,Mode:Mode.Link,Capabilities:{ LinkFrames:Support.Yes,
                    ExclusiveRequired:Support.No, Management:{Source:ManagementSource.事务模拟} profile}} current ||
                !ReferenceEquals(current,link.Session) || !ReferenceEquals(adapter.Profile,profile) ||
                profile.Interface!=current.InterfaceId || string.IsNullOrWhiteSpace(profile.Interface) ||
                profile.Revision==0 || string.IsNullOrWhiteSpace(identity) || identity.Length is <=4 or >32 || identity.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='-') ||
                profile.DeviceIdentity!=identity || !identity.StartsWith("SIM-",StringComparison.Ordinal) ||
                (profile.LocalAddress>>8)!=(target>>8) || (profile.LocalAddress&255) is 0 or 255 ||
                profile.LocalAddress==original || profile.LocalAddress==target ||
                action==ManagementAction.范围扫描 && profile.LocalAddress>original && profile.LocalAddress<target ||
                !Required(action).All(profile.Supports))
                throw new InvalidOperationException("非独立事务模拟、接口地址、身份或逐服务能力不满足。");
            return new(this,link,adapter,profile,review,action,target,pin,_managementGeneration,ManagementTime);
        }
    }

    public async Task<ManagementResult> ExecuteManagementAsync(ManagementPlan plan,bool confirmed,CancellationToken token=default)
    {
        if (!ReferenceEquals(plan.Owner,this) || !plan.Consume()) return new(请求被拒绝,"许可不属于此工作区或已使用。",false);
        if (!confirmed) return new(未执行,"未确认。",false);
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,plan.Link.Lifetime);
        using var journal=new ManagementJournal(ManagementFolder,plan);
        var events=new List<string>{plan.Preview};
        void Note(string message)=>events.Add($"{DateTimeOffset.UtcNow:O} {message}");
        ManagementResult Result(DiagnosticState state,string reason)
        {
            Note($"{state} · {reason}");
            return new(state,string.Join("\n",events),journal.Pending);
        }
        bool prepared=false, delivered=false;
        int phase=0;
        if (!_send.Wait(0)) return Result(请求被拒绝,"链路事务忙，不排队。");
        try
        {
            lock (_state) _activeManagement=lifetime;
            ValidateSession(plan);
            ValidateProduct(plan);
            plan.Deadline.Check(lifetime.Token);
            journal.Open();
            var replies=new ManagementReplies(plan.Link,plan.Profile.LocalAddress);
            lock (_dispatch) _managementReplies=replies;
            // _dispatch 串行消费。若核验期间又有应答入队，重新排空并检查，不让排队中的冲突越过交付点。
            // 读到同一输入版本即本次判定边界。持续变化则保守中止，不持有接收端的入队锁处理业务。
            void CheckEvidence(CancellationToken token, bool checkDeadline=false)
            {
                for (int attempt=0;attempt<8;attempt++)
                {
                    long version=plan.Link.FixtureRevision;
                    Drain(plan.Link);
                    replies.Check();
                    ValidateSession(plan);
                    if (checkDeadline) plan.Deadline.Check(token);
                    else token.ThrowIfCancellationRequested();
                    if (version==plan.Link.FixtureRevision) return;
                }
                throw new InvalidOperationException("应答持续变化，无法确认完整证据。");
            }
            void SealEvidence()
            {
                lock (_dispatch)
                {
                    CheckEvidence(lifetime.Token);
                    _managementReplies=null;
                }
            }
            async Task<ManagementReply> Exchange(ManagementService service,ushort address)
            {
                ValidateSession(plan);
                ValidateProduct(plan);
                plan.Deadline.Check(lifetime.Token);
                var request=plan.Request(service,++phase,address);
                using var stage=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                stage.CancelAfter(TimeSpan.FromSeconds(2));
                var ct=stage.Token;
                var batch=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool armed=false;
                // 超时后旧许可不能再被领取。撤销与最终领取共用临界区，不在接收路径等待文件。
                var gate=new Lock();
                bool closed=false;
                var permit=new AuthorizedFrame(plan.Link,()=>
                {
                    lock (gate)
                    {
                        if (closed) throw new InvalidOperationException("步骤已结束。");
                        if (service==地址写入)
                        {
                            journal.Verify();
                            if (!plan.Adapter.StillUnique(plan.Identity,plan.Original,plan.Destination))
                                throw new InvalidOperationException("交付前目标或地址占用已变化。");
                        }
                        ValidateProduct(plan);
                        lock (_dispatch)
                        {
                            CheckEvidence(ct,checkDeadline:true);
                            replies.Begin(request,batch);
                            if (service==地址写入) delivered=true;
                            armed=true;
                            return request;
                        }
                    }
                });
                try
                {
                    Note($"步骤 {phase} · {service} · {address:X4}");
                    var sent=await plan.Adapter.SendAsync(permit,ct).WaitAsync(ct).ConfigureAwait(false);
                    if (!sent.Submitted || !armed) throw new IOException("接口没有确认领取本次请求。");
                    await batch.Task.WaitAsync(ct).ConfigureAwait(false);
                    ManagementReply reply;
                    lock (_dispatch)
                    {
                        CheckEvidence(ct,checkDeadline:true);
                        reply=replies.Read(request);
                    }
                    Note($"应答 {phase} · {reply.Source:X4} · {reply.Identity} · 数量 {reply.Responders} · 完整 {reply.Complete} · 空闲 {reply.Vacant}");
                    if (!reply.Complete || reply.Responders<0) throw new InvalidDataException("应答证据不完整。");
                    return reply;
                }
                catch(OperationCanceledException) when (!lifetime.IsCancellationRequested && ct.IsCancellationRequested)
                { throw new TimeoutException("管理步骤超时。"); }
                finally
                {
                    lock (gate) closed=true;
                }
            }
            void Single(ManagementReply r)
            {
                if (r.Responders!=1 || r.Identity!=plan.Identity || r.Vacant)
                    throw new InvalidDataException("目标不唯一或身份不符。");
            }
            void Vacant(ManagementReply r)
            {
                if (!r.Vacant || r.Responders!=0 || r.Identity!="" || r.Programming)
                    throw new InvalidDataException("缺少完整空闲证据或出现地址冲突。");
            }
            if (plan.Action==ManagementAction.范围扫描)
            {
                int found=0,conflicts=0;
                for (ushort address=plan.Original;address<=plan.Destination;address++)
                {
                    if (address!=plan.Original) await Task.Delay(65,lifetime.Token).ConfigureAwait(false);
                    var item=await Exchange(个体检查,address);
                    if (item.Responders>1) conflicts++;
                    if (item.Responders>0) found++;
                    var readings=item.Responders is 0 or >1 ? Array.Empty<DeviceReading>() :
                        new[]{new DeviceReading(address&255,item.Identity,item.Programming)};
                    Note($"{plan.Review.Line}.{address&255} · "+(item.Responders>1 ? "地址冲突" :
                        plan.Review.Compare(address&255,readings,plan.Identity)));
                }
                SealEvidence();
                return Result(found==0 ? 未响应 : 已响应,$"响应地址 {found}，冲突 {conflicts}，无响应不能证明离线。");
            }
            if (plan.Action==ManagementAction.核对目标)
            {
                Single(await Exchange(个体检查,plan.Original));
                SealEvidence();
                return Result(已响应,"仅模拟身份核对，未绑定工程。");
            }
            if (plan.Action==ManagementAction.模拟改址)
            {
                Vacant(await Exchange(地址占用,plan.Destination));
                var candidate=await Exchange(编程识别,plan.Original);
                Single(candidate);
                if (!candidate.Programming) throw new InvalidDataException("不处于编程模式。");
                ValidateProduct(plan);
                ValidateSession(plan);
                plan.Deadline.Check(lifetime.Token);
                lock (_dispatch) CheckEvidence(lifetime.Token);
                journal.Prepare();
                prepared=true;
                plan.Deadline.Check(lifetime.Token);
                Single(await Exchange(地址写入,plan.Original));
                Note("可能已执行，等待独立回读。");
            }
            Single(await Exchange(身份回读,plan.Destination));
            Vacant(await Exchange(地址占用,plan.Original));
            ValidateProduct(plan);
            SealEvidence();
            journal.Archive("verified",string.Join("\n",events));
            return Result(回读确认成功,"新址唯一身份一致，旧址已核实，仅模拟，未修改工程。");
        }
        catch(Exception error)
        {
            if (delivered) return Result(结果不确定,"写入已交付，可能已执行。"+error.Message+" 保留未决意图，仅允许人工只读核对。");
            if (prepared)
            {
                try { journal.Archive("not-sent",string.Join("\n",events)+"\n未交付 "+error.Message); }
                catch(Exception failure) { return Result(需要人工恢复,"未交付，归档失败。"+failure.Message); }
            }
            return Result(journal.Pending ? 需要人工恢复 : error switch
            {
                OperationCanceledException => 用户取消, TimeoutException => 通信超时,
                IOException => 通信异常, _ => 请求被拒绝
            },error.Message);
        }
        finally
        {
            lock (_dispatch) _managementReplies=null;
            lock (_state)
            {
                _activeManagement=null;
                // 其他在旧现场状态下生成的改址预览均已失效。
                if (delivered) ++_managementGeneration;
            }
            _send.Release();
        }
    }
}
