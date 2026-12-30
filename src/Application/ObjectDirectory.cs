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

    internal static byte ApplicationObject(IEnumerable<ManagementPdu> records,byte requested,StringBuilder report)
    {
        var entries=records.Where(p=>p.Code==ManagementCode.属性响应 && p.Property is {Object:0,Pid:71}).ToArray();
        if(entries.Length==0) return requested;
        int size=DirectoryCount(entries.Where(p=>p.Property!.Value.Start==0));
        ushort?[] types=new ushort?[size];
        foreach(var p in entries)
        {
            var slot=p.Property!.Value;
            if(slot.Start==0) continue;
            Require(slot.Count>0 && slot.Start-1+slot.Count<=types.Length && p.Data.Length==2*slot.Count,
                "对象表页拒绝、范围或类型宽度不符。");
            for(int i=0;i<slot.Count;i++)
            {
                int index=slot.Start-1+i;
                ushort type=BinaryPrimitives.ReadUInt16BigEndian(p.Data.AsSpan(i*2,2));
                Require(types[index]==null || types[index]==type,"对象表重叠元素冲突。");
                types[index]=type;
            }
        }
        Require(types[0]==0 && !types.Contains(null),"对象表缺页或设备对象不符。");
        var apps=Enumerable.Range(0,types.Length).Where(i=>types[i]==3).ToArray();
        report.AppendLine($"对象表 {types.Length} 项 · 应用对象索引 [{string.Join(", ",apps)}]");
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
