using System.Text.Json;
using static Knx.Application.ProgrammingFiles;

namespace Knx.Application;

// 沿用 M12 的跨会话文件租约、意图与原子归档。编程证据不参与协议回放和改址核验。
internal sealed partial class ManagementJournal
{
    internal void PrepareProgram(ProgramIntent intent)
    {
        if (!plan.Programming) throw new InvalidOperationException();
        PrepareEvidence(ProgrammingFiles.Encode(intent));
    }

    internal ProgramIntent ReadProgram()
    {
        if (!plan.Programming) throw new InvalidOperationException();
        var raw=ReadEvidence();
        var intent=ProgrammingFiles.Decode<ProgramIntent>(raw);
        if (intent.Operation!=OriginalOperation || intent.Session!=_record!.Session || intent.Version!=1)
            throw new InvalidDataException("编程意图版本、会话或任务不符。");
        return intent;
    }

    internal void ObserveProgram(byte[] raw)
    {
        if (!plan.Programming || _record==null) throw new InvalidOperationException();
        string prefix=Prefix(_record)+"."+plan.Operation.ToString("N");
        // 先登记本次读操作。若归档前原件丢失，下次恢复也不能当作从未观察过。
        Save(prefix+".read",System.Security.Cryptography.SHA256.HashData(raw));
        SaveObservation(prefix+".after.json",raw);
    }

    // 任一已留存的相反回读都阻止自动结案。只读恢复只可补充缺少的独立观察。
    internal void CheckReadings(ProgramIntent intent,bool required)
    {
        string prefix=_path+"."+intent.Operation.ToString("N");
        var expected=Encode(intent.Result);
        bool found=false;
        string folder=Path.GetDirectoryName(prefix)!;
        string pattern=Path.GetFileName(prefix)+".*";
        var indices=Directory.EnumerateFiles(folder,pattern+".read").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(folder,pattern+".after.json"))
        {
            string index=path[..^".after.json".Length]+".read";
            if (!indices.Remove(index) || !Read(path).AsSpan().SequenceEqual(expected) ||
                !Read(index).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(expected)))
                throw new InvalidDataException("回读证据损坏或与原始计划冲突，禁止结案。");
            found=true;
        }
        if (indices.Count!=0) throw new InvalidDataException("原始回读丢失，禁止覆盖。");
        if (required && !found) throw new InvalidDataException("已归档替身缺少原始回读。");
    }

    // 从当前状态沿每次交付的前置快照逆查。较早但有效的旧文件、断链或分叉均不可充当最新状态。
    internal void CheckPrevious(ProgramState? state)
    {
        if (!plan.Programming || _lease==null) throw new InvalidOperationException();
        var history=Directory.EnumerateFiles(Path.GetDirectoryName(_path)!,Path.GetFileName(_path)+".*.verified")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (state!=null)
        {
            string prefix=_path+"."+state.Operation.ToString("N");
            if (!history.Remove(prefix+".verified"))
                throw new InvalidDataException("缺少结案记录或出现历史循环。");
            byte[] bytes=Read(prefix+".verified");
            var intent=JsonSerializer.Deserialize<Intent>(bytes);
            byte[] raw=Read(prefix+".before.json");
            if (intent==null || !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(intent)) ||
                intent.Operation!=state.Operation || intent.Session!=state.Session || intent.Source!=Source ||
                intent.Identity!=plan.Identity || intent.EvidenceHash!=Digest(intent,raw))
                throw new InvalidDataException("旧结案记录不完整。");
            var original=Decode<ProgramIntent>(raw);
            if (original.Version!=1 || !Encode(original.Result).AsSpan().SequenceEqual(Encode(state)))
                throw new InvalidDataException("替身状态与已核验基线不符。");
            CheckReadings(original,true);
            state=original.Before;
        }
        if (history.Count!=0) throw new InvalidDataException("替身状态缺失、回退或分叉，请人工核查。");
    }
}
