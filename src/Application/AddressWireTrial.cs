using Knx.Core;
using Knx.Core.Contracts;
using static Knx.Application.DiagnosticState;
using static Knx.Core.ManagementCode;

namespace Knx.Application;

// 仅适用于已知完整、封闭的离线样本。清单列出全部设备的序列地址响应，每行一条。
// 它与录制的现场片段分开，不能从一次扫描未响应推导该地址可用。
public sealed record OfflineLineImage(string SerialResponses,bool Complete,string AdditionalResponses);

public sealed partial class ManagementInspection
{
    private readonly Guid _session=Guid.NewGuid();
    private int _trialBusy;

    public ManagementResult VerifySerialWrite(string folder,InspectionInput input,
        Func<OfflineLineImage> before, Func<OfflineLineImage> after, Func<string,bool> confirm,
        bool recovery=false,CancellationToken token=default,TimeProvider? clock=null)
    {
        if(Interlocked.Exchange(ref _trialBusy,1)!=0) return new(请求被拒绝,"离线核验忙。",false);
        try { return VerifyCore(folder,input,before,after,confirm,recovery,token,clock??TimeProvider.System); }
        finally { Volatile.Write(ref _trialBusy,0); }
    }

    private ManagementResult VerifyCore(string folder,InspectionInput input,Func<OfflineLineImage> before,
        Func<OfflineLineImage> after,Func<string,bool> confirm,bool recovery,CancellationToken token,TimeProvider clock)
    {
        ManagementJournal? journal=null;
        bool prepared=false,submitted=false;
        var evidence=new List<string>();
        void Note(string s)=>evidence.Add($"{DateTimeOffset.UtcNow:O} · {s}");
        ManagementResult Finish(DiagnosticState state,string reason)
        {
            Note(reason);
            return new(state,string.Join("\n",evidence),journal?.Pending==true);
        }
        try
        {
            Require(_current() && input.Task==InspectionTask.改址记录复核 && !input.Format.IndicationsOnly,
                "工程、任务或格式不允许。");
            Require(_review.ExpectedProduct==null && !_review.Imported && _review.Device.Model=="",
                "无法从离线地址清单确认产品或导入依据。");
            int number=_review.Parse(input.End);
            _review.Parse(Original);
            _review.CheckDestination(number);
            ushort original=_review.Snapshot.Address(_review.Device);
            ushort destination=(ushort)((original&0xff00)|number);
            int local=_review.ParseLocal(input.Local);
            Require(local!=number && local!=(original&255),"接口地址冲突。");
            var serial=Bytes(input.Serial);
            ManagementCodec.CheckSerial(serial);
            string identity=Convert.ToHexString(serial);
            string transport=$"{input.Format.Name} · {input.Local} · 通道 {input.Channel}";
            var context=new JournalTarget(Guid.NewGuid(),_session,_review,identity,transport,original,destination,recovery,true);
            journal=new ManagementJournal(folder,context);
            journal.Open();
            var deadline=new ManagementDeadline(clock);
            void Guard()
            {
                Require(_current(),"工程或工作区已变化。");
                deadline.Check(token);
            }

            void Validate(OfflineLineImage image,bool moved)
            {
                Require(image.Complete,"缺少完整封闭样本。");
                ushort expected=moved?destination:original;
                var occupied=new HashSet<ushort>();
                var identities=new HashSet<string>(StringComparer.Ordinal);
                byte seq=input.ResponseSequence;
                IEnumerable<ManagementPdu> Decode(string rows)
                {
                    Require(rows.Length<=200000,"样本过大。");
                    var lines=rows.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
                    Require(lines.Length is >0 and <=253,"样本为空或超限。");
                    foreach(var line in lines)
                    {
                        token.ThrowIfCancellationRequested();
                        var raw=Bytes(line);
                        var p=ManagementCodec.Parse(input.Format.Unwrap(raw,input.Channel,seq++));
                        Require(p.Kind==FrameKind.Indication && p.Sequence==null && p.Source>>8==original>>8 &&
                            (p.Source&255) is >0 and <254 && (p.Source&255)!=local,"样本方向、范围或接口地址不符。");
                        Note($"离线输入 {Convert.ToHexString(raw)}");
                        yield return p;
                    }
                }
                foreach(var p in Decode(image.SerialResponses))
                {
                    Require(p.Code==序列地址响应 && occupied.Add(p.Source) && identities.Add(p.Hex[..12]),
                        "重复地址、身份冲突或非序列定位响应。");
                    Require((p.Source==expected)==Matches(p,identity),"设备地址或序列身份不一致。");
                }
                Require(occupied.Contains(expected) && !occupied.Contains(moved?original:destination),"缺少目标或地址被占用。");
                var extra=Decode(image.AdditionalResponses).ToArray();
                Require(extra.Length==1 && extra[0].Source==expected && (moved ?
                    extra[0].Code==描述响应 && (extra[0].Destination&255)==local && extra[0].Destination>>8==original>>8 :
                    extra[0].Code==编程地址响应),"编程目标不唯一或目标描述回读有误。");
            }
            string preview=$"离线封闭样本 · {(recovery?"只读恢复":"序列号改址字节核对")} · {context.Operation}\n{Target}\n"+
                $"{transport} · {identity} · {Original} → {input.End} · 60 秒有效。不发送，未知结果只读恢复。";
            Note(preview);
            if(!recovery) Validate(before(),false);
            Guard();
            if(!confirm(preview)) return Finish(未执行,"未确认。");
            Guard();
            if(!recovery)
            {
                Validate(before(),false);
                Guard();
                journal.Prepare();
                prepared=true;
                Guard();
                var request=ManagementCodec.AddressWrite(destination,serial);
                var packet=input.Format.Wrap(request,input.Channel,input.RequestSequence);
                var recorded=Bytes(input.Packets);
                Require(packet.AsSpan().SequenceEqual(recorded),"既有写入记录与目标报文不符。");
                Validate(before(),false);
                journal.Verify();
                Guard();
                submitted=true;
                Note("离线单次写入记录匹配 "+Convert.ToHexString(packet));
            }
            Validate(after(),true);
            Guard();
            journal.Archive("verified",string.Join("\n",evidence));
            return Finish(回读确认成功,"仅封闭离线样本中新址身份、DD0 与旧址清单相符，未发送，未修改工程。");
        }
        catch(Exception e)
        {
            if(submitted) return Finish(结果不确定,e.Message+" 禁止重发，保留未决。");
            if(prepared)
            {
                try { journal!.Archive("not-sent",string.Join("\n",evidence)+"\n未交付 "+e.Message); }
                catch(Exception ex) { return Finish(需要人工恢复,"未交付，归档失败。"+ex.Message); }
            }
            return Finish(journal?.Pending==true?需要人工恢复:e is OperationCanceledException?用户取消:请求被拒绝,e.Message);
        }
        finally { journal?.Dispose(); }
    }
}
