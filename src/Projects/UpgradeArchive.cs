using System.Text;

namespace Knx.Projects;

public static partial class ProjectStore
{
    // 同目录临时归档校验完成后一次发布。已有存档仅可逐字节复核，不能覆盖。
    private static void ArchiveV2(string path,StoredProject prior)
    {
        string target = path+".v2-archive";
        string receipt = ManualDeviceEvidence.FileName(prior.Data.Id);
        Dictionary<string,byte[]> Capture()
        {
            var files = new Dictionary<string,byte[]> { ["original.knxwork"]=Bytes(path), ["Origins.json"]=Bytes(receipt) };
            void Include(string source,string name)
            {
                if (Directory.Exists(source)) throw new IOException("升级存档来源被占用 "+name);
                if (File.Exists(source)) files.Add(name,Bytes(source));
            }
            Include(receipt+".retired","Origins.json.retired");
            Include(receipt+".bak","Origins.json.bak");
            Include(receipt+".retired.bak","Origins.json.retired.bak");
            Include(path+".bak","original.knxwork.bak");
            Include(path+".v1.bak","original.knxwork.v1.bak");
            if (Hash(files["original.knxwork"])!=prior.Stamp || ManualDeviceEvidence.Inspect(prior.Data).Earlier==null)
                throw new IOException("原工程或退役记录与来源凭据不匹配，无法升级。");
            if (files.TryGetValue("original.knxwork.bak",out var old))
            {
                var previous = Decode(old);
                if (!previous.Migrated && !ManualDeviceEvidence.ValidPrevious(previous.Data))
                    throw new IOException("上版备份缺少配套有效来源凭据，无法升级。");
            }
            files.Add("SHA256.txt",Encoding.UTF8.GetBytes(string.Join("\n",files.Select(f=>Hash(f.Value)+"  "+f.Key))));
            return files;
        }
        var original = Capture();
        void Verify(string folder)
        {
            if (Directory.EnumerateFileSystemEntries(folder).Count()!=original.Count ||
                original.Any(item=>!Bytes(Path.Combine(folder,item.Key)).AsSpan().SequenceEqual(item.Value)))
                throw new IOException("升级存档不符，禁止覆盖。");
        }
        if (!Directory.Exists(target))
        {
            var stage = path+"."+Guid.NewGuid().ToString("N")+".stage";
            Directory.CreateDirectory(stage);
            try
            {
                foreach (var item in original)
                {
                    using var file = new FileStream(Path.Combine(stage,item.Key),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    file.Write(item.Value);
                    file.Flush(true);
                }
                Verify(stage);
                Directory.Move(stage,target);
            }
            finally { if (Directory.Exists(stage)) Directory.Delete(stage,true); }
        }
        Verify(target);
        if (!Capture()["SHA256.txt"].AsSpan().SequenceEqual(original["SHA256.txt"]))
            throw new IOException("升级资料已变化，请重新核对。");
    }
}
