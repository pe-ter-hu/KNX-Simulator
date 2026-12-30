using System.Buffers.Binary;
using System.Text;
using Knx.Core;

namespace Knx.Application;

public sealed partial class ManagementInspection
{
    // PID_IO_LIST 的元素从 1 起，对象索引从 0 起。64 是本软件的资源上限。
    internal static int DirectorySize(ManagementPdu response)
    {
        Require(response.Property is {Object:0,Pid:71,Start:0,Count:1} && response.Word is >0 and <=64,
            "对象表计数缺失或超出支持范围 1～64。");
        return response.Word;
    }

    internal static int DirectoryCount(IEnumerable<ManagementPdu> replies)
    {
        var values=replies.Select(DirectorySize).Distinct().ToArray();
        Require(values.Length==1,"对象表缺少唯一计数。");
        return values.Single();
    }

    // 每个元素只记首次采信位置。回环的非请求页只能比较，不能填补空位。
    internal sealed class DirectoryEvidence(int size)
    {
        private (ushort Type,int Step,ulong Sequence)?[] _items=new (ushort,int,ulong)?[size];

        // 观察可能先见页再见计数。确认实际边界时先检查已采信页，再收紧余下窗口。
        public void ConfirmSize(int count)
        {
            for(int i=count;i<_items.Length;i++)
                if(_items[i] is {} first)
                    throw new InvalidDataException($"步骤 {first.Step} #{first.Sequence} 的 PID 71 第 {i+1} 项越界。");
            Array.Resize(ref _items,count);
        }

        // 返回本页是否含有尚未采信的元素。相同的重叠值不改变首次证据。
        public bool CheckPage(ManagementPdu p,int step,ulong sequence,bool accept)
        {
            var slot=p.Property!.Value;
            Require(slot.Start>0 && slot.Count>0 && p.Data.Length==2*slot.Count,
                $"步骤 {step} 的 PID 71 第 {slot.Start} 项被拒绝或元素宽度不符。");
            bool added=false;
            for(int i=0;i<slot.Count;i++)
            {
                int position=slot.Start+i;
                Require(position<=_items.Length,$"步骤 {step} 的 PID 71 第 {position} 项越界。");
                ushort type=BinaryPrimitives.ReadUInt16BigEndian(p.Data.AsSpan(i*2,2));
                if(_items[position-1] is {} first)
                {
                    if(first.Type!=type)
                        throw new InvalidDataException($"PID 71 第 {position} 项冲突，首次步骤 {first.Step} "+
                            $"#{first.Sequence} 为 {first.Type:X4}，反证步骤 {step} #{sequence} 为 {type:X4}。");
                    continue;
                }
                added=true;
                if(accept) _items[position-1]=(type,step,sequence);
            }
            return added;
        }

        public int[] Applications()
        {
            Require(_items[0]?.Type==0 && !_items.Contains(null),"对象表缺页或设备对象不符。");
            return Enumerable.Range(0,_items.Length).Where(i=>_items[i]?.Type==3).ToArray();
        }
    }

    internal static byte ApplicationObject(IEnumerable<ManagementPdu> records,byte requested,StringBuilder report)
    {
        var entries=records.Select((p,i)=>(Pdu:p,Step:i+1))
            .Where(x=>x.Pdu.Code==ManagementCode.属性响应 && x.Pdu.Property is {Object:0,Pid:71}).ToArray();
        if(entries.Length==0) return requested;
        int size=DirectoryCount(entries.Select(x=>x.Pdu).Where(p=>p.Property!.Value.Start==0));
        var directory=new DirectoryEvidence(size);
        foreach(var (p,step) in entries)
            if(p.Property!.Value.Start!=0) directory.CheckPage(p,step,(ulong)step,true);
        var apps=directory.Applications();
        report.AppendLine($"对象表 {size} 项 · 应用对象索引 [{string.Join(", ",apps)}]");
        if(requested!=0)
        {
            Require(apps.Contains(requested),"指定索引与对象表不符。");
            return requested;
        }
        if(apps.Length==1) return (byte)apps[0];
        report.AppendLine("无唯一应用对象，不自动选择。");
        return 0;
    }
}
