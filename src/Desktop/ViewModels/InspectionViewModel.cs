using Knx.Application;
using Knx.Core.Contracts;

namespace Knx.ViewModels;

public sealed class InspectionViewModel : Bindable
{
    private readonly ManagementInspection _inspection;
    public string Target=>_inspection.Target;
    public IReadOnlyList<IManagementFormat> Formats { get; }
    public InspectionTask[] Tasks=>Enum.GetValues<InspectionTask>();
    public IManagementFormat Format { get=>field; set { if(Set(ref field,value)) Reset(); } }
    public InspectionTask Task { get=>field; set { if(Set(ref field,value)) Reset(); } }
    public string Local { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string End { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string Serial { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string Index { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string Channel { get=>field; set { if(Set(ref field,value)) Reset(); } }="0";
    public string Tx { get=>field; set { if(Set(ref field,value)) Reset(); } }="0";
    public string Rx { get=>field; set { if(Set(ref field,value)) Reset(); } }="0";
    public string Input { get=>field; set { if(Set(ref field,value)) Reset(); } }="";
    public string Report {get=>field;private set=>Set(ref field,value);}="";
    public string Status {get=>field;private set=>Set(ref field,value);}="";
    public Func<string?> Pick {get;set;}=()=>null;
    public ActionCommand Analyze {get;}
    public ActionCommand Export {get;}
    public ActionCommand Clear {get;}

    public InspectionViewModel(ManagementInspection inspection,IReadOnlyList<IManagementFormat> formats)
    {
        _inspection=inspection;
        Formats=formats;
        Format=formats[0];
        End=inspection.Original;
        Analyze=new(Run);
        Clear=new(()=>{ Input=""; Reset(); });
        Export=new(()=>
        {
            try
            {
                var current=Report;
                if(current.Length==0 || Pick() is not {} file || current!=Report) return;
                if(!string.Equals(Path.GetExtension(file),".txt",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("只能导出新的 TXT 报告。");
                using var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                stream.Write(System.Text.Encoding.UTF8.GetBytes(current));
                stream.Flush(true);
                Status="离线报告已导出。";
            }
            catch(Exception ex) { Status="导出失败 · "+ex.Message; }
        },()=>Report.Length!=0);
    }

    private void Reset()
    {
        Report="";
        Status="未核验 · 输入变更后需重新核验";
        Export?.Refresh();
    }

    private void Run()
    {
        Reset();
        try
        {
            static byte Number(string value)=>byte.TryParse(value,out byte n)?n:
                throw new InvalidDataException("对象索引、通道和序号应为 0～255 十进制整数。");
            var response=_inspection.Inspect(new(Format,Task,Local,End,Serial,
                Task is InspectionTask.设备信息 or InspectionTask.编号连接设备信息 ? (string.IsNullOrWhiteSpace(Index)?(byte)0:Number(Index)):(byte)0,Number(Channel),Number(Tx),Number(Rx),Input));
            Report=response.Report;
            Status="离线核验 · "+response.State;
            Export.Refresh();
        }
        catch(Exception e) {Status=e.Message;}
    }
}
