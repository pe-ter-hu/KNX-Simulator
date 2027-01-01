using System.Diagnostics;
using System.Text.Json;
using static Knx.Application.ProgrammingFiles;

namespace Knx.Application;

// 租约约束所有遵守演练协议的实例。校验期间保留读句柄，只有要移名的文件允许删除共享。
internal sealed class ProgramPins : IDisposable
{
    private readonly List<FileStream> _files=[];
    internal void Hold(string path,bool rename=false)
    {
        if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("交付材料不能是重解析点。");
        _files.Add(new(path,FileMode.Open,FileAccess.Read,rename ? FileShare.Read|FileShare.Delete : FileShare.Read));
    }
    public void Dispose()
    {
        foreach(var file in _files) file.Dispose();
    }
}

// 仅 M13 维护尝试链。链头随未决意图持久化，结案后随原意图一起移名。
internal sealed partial class ManagementJournal
{
    private sealed record ReadingHead(int Count,string Tail);
    private sealed record ReadingStep(int Index,Guid Operation,Guid Session,Guid Attempt,Guid Reader,
        int Phase,string Parent,string Digest);
    private sealed record Reading(ReadingStep Receipt,byte[] Original);
    internal string? PendingSeal=>_record?.EvidenceHash;

    internal void PrepareProgram(ProgramIntent intent)
    {
        if (!plan.Programming) throw new InvalidOperationException();
        PrepareEvidence(Encode(intent));
    }

    private void CheckOrphans()
    {
        string folder=Path.GetDirectoryName(_path)!;
        if (Directory.EnumerateFileSystemEntries(folder,plan.Identity+".state.*.tmp.prior").Any())
        {
            _orphaned=true;
            throw new InvalidDataException("发现交付中断的前态，保留隔离，禁止自动复位或重发。");
        }
        string pattern=Path.GetFileName(_path)+".*";
        foreach(string file in Directory.EnumerateFileSystemEntries(folder,pattern))
        {
            if (!file.EndsWith(".step",StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".read",StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".after.json",StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".next",StringComparison.OrdinalIgnoreCase)) continue;
            string suffix=file[(_path.Length+1)..];
            if (suffix.Length>32 && suffix[32]=='.' && File.Exists(_path+"."+suffix[..32]+".before.json") &&
                !suffix.EndsWith(".next",StringComparison.OrdinalIgnoreCase)) continue;
            _orphaned=true;
            throw new InvalidDataException("回读证据孤立或链头更新中断，保留隔离。");
        }
    }

    private static ProgramIntent DecodeProgram(Intent record,byte[] raw)
    {
        if (record.Readings==null)
            throw new InvalidDataException("旧版编程记录缺少独立回读历史，保留隔离，禁止自动升级或结案。");
        var intent=Decode<ProgramIntent>(raw);
        if (intent.Version!=2 || intent.Operation!=record.Operation || intent.Session!=record.Session ||
            intent.Target.Project!=record.Project || intent.Target.Device!=record.Device || intent.Target.Identity!=record.Identity)
            throw new InvalidDataException("编程意图版本、目标、会话或任务不符。");
        return intent;
    }

    internal ProgramIntent ReadProgram()
    {
        if (!plan.Programming) throw new InvalidOperationException();
        return DecodeProgram(_record!,ReadEvidence());
    }

    internal void ProtectIntent(ProgramPins pins,bool archive=false)
    {
        pins.Hold(_path,archive);
        pins.Hold(Prefix(_record!)+".before.json");
        Verify();
    }

    private static string StepPath(string prefix,ReadingStep step)=>
        $"{prefix}.{step.Index:D8}.{step.Attempt:N}.{step.Phase:D4}.step";

    // 先落盘不可覆盖的阶段记录，再替换同目录链头。两者之间中断也会留下可检测的不一致。
    private ReadingStep Next(int phase,string digest)
    {
        var record=_record!;
        var head=record.Readings!;
        return new(checked(head.Count+1),record.Operation,record.Session,plan.Operation,plan.Session,
            phase,head.Tail,digest);
    }

    private void Append(ReadingStep step)
    {
        var record=_record!;
        string prefix=Prefix(record);
        byte[] bytes=Encode(step);
        Save(StepPath(prefix,step),bytes);
        var next=record with {Readings=new(step.Index,Hash(bytes))};
        next=next with {EvidenceHash=Digest(next,ReadEvidence())};
        string path=prefix+".next";
        Save(path,JsonSerializer.SerializeToUtf8Bytes(next));
        Verify();
        File.Replace(path,_path,null);
        _record=next;
        Verify();
    }

    internal byte[] ObserveProgram(string device)
    {
        if (!plan.Programming || _record==null) throw new InvalidOperationException();
        string prefix=Prefix(_record)+"."+plan.Operation.ToString("N");
        Append(Next(1,""));
        Trace.WriteLine("M13 已登记尝试");
        byte[] raw=Read(device);
        var receipt=Next(2,Hash(raw));
        Save(prefix+".read",Encode(receipt));
        Trace.WriteLine("M13 已写登记");
        Append(receipt);
        Trace.WriteLine("M13 原件前");
        byte[] envelope=JsonSerializer.SerializeToUtf8Bytes(new Reading(receipt,raw));
        SaveObservation(prefix+".after.json",envelope);
        Trace.WriteLine("M13 已写原件");
        Append(Next(3,Hash(envelope)));
        Trace.WriteLine("M13 尝试完成");
        return raw;
    }

    internal void CheckReadings(ProgramIntent intent,bool required,ProgramPins? pins=null)=>
        CheckReadings(_record!,intent,required,pins);

    // 以意图内的计数和尾摘要确定应有的证据全集。目录枚举仅用于检测丢失、多余和分叉。
    private void CheckReadings(Intent record,ProgramIntent intent,bool required,ProgramPins? pins)
    {
        var head=record.Readings!;
        string prefix=Prefix(record);
        string folder=Path.GetDirectoryName(prefix)!;
        string pattern=Path.GetFileName(prefix)+".*";
        var files=Directory.EnumerateFileSystemEntries(folder,pattern)
            .Where(p=>p.EndsWith(".step",StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".read",StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".after.json",StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".next",StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.Ordinal);
        var starts=files.Where(p=>p.EndsWith(".0001.step",StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        static InvalidDataException Broken()=>new("回读证据缺失、损坏、尝试冲突或历史回退，禁止结案。");
        if (head.Count<0 || head.Count%3!=0 || required && head.Count==0 ||
            files.Count!=5L*(head.Count/3)) throw Broken();
        string tail=Hash(Encode(intent));
        var seen=new HashSet<Guid>();
        int index=0;
        byte[] expected=Encode(intent.Result);
        void Match(string path,byte[] bytes)
        {
            if (!files.Remove(path)) throw Broken();
            pins?.Hold(path);
            if (!Read(path,6*1024*1024).AsSpan().SequenceEqual(bytes)) throw Broken();
        }
        foreach(string path in starts.ToArray())
        {
            var start=Decode<ReadingStep>(Read(path));
            if (start.Attempt==Guid.Empty || start.Reader==Guid.Empty || !seen.Add(start.Attempt) ||
                start.Attempt==intent.Operation && (index!=0 || start.Reader!=intent.Session)) throw Broken();
            ReadingStep VerifyStep(int phase,string digest)
            {
                var step=new ReadingStep(++index,intent.Operation,intent.Session,start.Attempt,start.Reader,phase,tail,digest);
                byte[] bytes=Encode(step);
                Match(StepPath(prefix,step),bytes);
                tail=Hash(bytes);
                return step;
            }
            VerifyStep(1,"");
            var receipt=VerifyStep(2,Hash(expected));
            string attempt=prefix+"."+start.Attempt.ToString("N");
            Match(attempt+".read",Encode(receipt));
            byte[] envelope=JsonSerializer.SerializeToUtf8Bytes(new Reading(receipt,expected));
            Match(attempt+".after.json",envelope);
            VerifyStep(3,Hash(envelope));
        }
        if (files.Count!=0 || index!=head.Count || tail!=head.Tail) throw Broken();
    }

    // 沿交付前态逆查，每一代都绑定前一份完整归档摘要，包括其回读链头。
    internal string CheckPrevious(ProgramState? state,ProgramPins? pins=null)
    {
        if (!plan.Programming || _lease==null) throw new InvalidOperationException();
        var history=Directory.EnumerateFiles(Path.GetDirectoryName(_path)!,Path.GetFileName(_path)+".*.verified")
            .ToHashSet(StringComparer.Ordinal);
        string? latest=null,expected=null;
        while (state!=null)
        {
            string prefix=_path+"."+state.Operation.ToString("N");
            if (!history.Remove(prefix+".verified"))
                throw new InvalidDataException("缺少结案记录或出现历史循环。");
            pins?.Hold(prefix+".verified");
            pins?.Hold(prefix+".before.json");
            byte[] bytes=Read(prefix+".verified");
            var seal=Hash(bytes);
            latest??=seal;
            var intent=JsonSerializer.Deserialize<Intent>(bytes);
            byte[] raw=Read(prefix+".before.json");
            if (intent==null || !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(intent)) ||
                intent.Operation!=state.Operation || intent.Session!=state.Session || intent.Source!=Source ||
                intent.Identity!=plan.Identity || intent.EvidenceHash!=Digest(intent,raw) ||
                expected!=null && expected!=seal)
                throw new InvalidDataException("旧结案记录不完整。");
            var original=DecodeProgram(intent,raw);
            if (!Encode(original.Result).AsSpan().SequenceEqual(Encode(state)))
                throw new InvalidDataException("替身状态与已核验基线不符。");
            if (_observation!=null && pins!=null) Trace.WriteLine("M13 历史核验");
            CheckReadings(intent,original,true,pins);
            expected=original.PreviousSeal;
            state=original.Before;
        }
        if (history.Count!=0 || expected is not (null or ""))
            throw new InvalidDataException("替身状态缺失、回退或分叉，请人工核查。");
        return latest??"";
    }
}
