using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Usb;
using Knx.ViewModels;
using static Knx.Application.DiagnosticState;

namespace M3.Tests;

internal static partial class Program
{
    private sealed class BoundaryClock:TimeProvider
    {
        public Action? Next;
        public override long GetTimestamp()
        {
            Interlocked.Exchange(ref Next,null)?.Invoke();
            return base.GetTimestamp();
        }
    }

    private sealed record PageCheck(string First,string? Counter=null,int Element=0,
        int FirstStep=0,int Step=0,bool Version=false)
    {
        public bool Verify(string name,DiagnosticState state,int claims,string report,int tx,bool valid)
        {
            bool shown=report.Contains("版本 20（1.4）");
            bool first=report.Contains(First,StringComparison.Ordinal);
            bool contrary=Counter!=null && report.Contains(Counter,StringComparison.Ordinal);
            bool location=Element>0 && report.Contains($"PID 71 第 {Element} 项冲突") &&
                report.Contains($"首次步骤 {FirstStep} ") && report.Contains($"反证步骤 {Step} ");
            bool ok=valid && tx==0 && first && (Counter==null || contrary) && (Element==0 || location) &&
                shown==Version && (Version || !report.Contains("应用厂家 ") && !report.Contains("固定应用号与版本相符"));
            Console.WriteLine($"目录|{name}|{state}|{claims}|{shown}|{first}|{(Counter==null?"-":contrary.ToString())}|"+
                $"{(Element==0?"-":location.ToString())}|{tx}|{ok}|{First}|{Counter}|{Element}|{FirstStep}|{Step}");
            return ok;
        }
    }

    private static async Task<bool> DirectoryTests()
    {
        bool all=await EvidenceOrderCases(true);
        const string local="1.1.254",address="1.1.1",
            size="2900B060110111FE0703D6004710000003",
            page="2900B060110111FE0B03D600473001000000010003",
            type="2900B060110111FE0703D6020110010003",
            app="2900B060110111FE0A03D6020D1001AABB000114",
            bad="2900B060110111FE0703D6004710030004",
            same="2900B060110111FE0703D6004710030003";
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var hid=new Hid();
            await using var usb=new OnlineWorkspace(new Factory(()=>new UsbAdapter(hid)),UsbOptions)
                {ManagementFolder=temp.FullName};
            var id=SetupRead(usb);
            usb.Connect(); await Ready(usb);
            var vm=new SessionObservationViewModel(usb,id,()=>true)
                {Local=local,Query=SessionQuery.设备与应用,Confirm=_=>true};
            void Receive(string raw)=>hid.Receive(Padded($"0113{raw.Length/2+8:X2}0008{raw.Length/2:X4}01030000"+raw));
            async Task Observe(string name,PageCheck check,DiagnosticState expected,params string[] frames)
            {
                vm.Observe.Execute(null);
                bool clear=vm.Report=="" && vm.Detail=="" && !vm.Export.CanExecute(null);
                foreach(var raw in frames) Receive(raw);
                await vm.Pending;
                string path=Path.Combine(temp.FullName,name+".txt");
                var state=Enum.Parse<DiagnosticState>(vm.Status);
                vm.Pick=()=>path;
                vm.Export.Execute(null);
                string contents=File.ReadAllText(path);
                all&=check.Verify(name,state,0,contents,usb.Tx,clear && contents==vm.Report &&
                    state==expected && hid.Writes.Count==4 && (expected!=请求被拒绝 || vm.Detail.Contains("冲突")));
            }
            await Observe("被动合法倒序与同值",new(page,Version:true),已响应,page,size,same,type,app);
            await Observe("被动版本后反证及导出",new(page,bad,3,1,1),请求被拒绝,size,page,type,app,bad);
            await Observe("被动反序覆盖",new(bad,page,3,1,1),请求被拒绝,bad,size,page,type,app);
            await Observe("被动新事务无历史污染",new(page,Version:true),已响应,size,page,type,app);
            var inspection=new ManagementInspection(usb.Projects.Editor,id,temp.FullName,()=>true);
            var offline=inspection.Inspect(new(new CemiManagementFormat(),InspectionTask.设备信息,local,address,
                "",0,0,0,0,string.Join('\n',size,page,type,app,bad)));
            all&=new PageCheck(page,bad,3,2,5).Verify("离线原始行号",offline.State,0,offline.Report,usb.Tx,
                offline.State==请求被拒绝);
            // 原编号连接在最终上下文检查之前直接把可信版本写入报告。
            int checks=0;
            var changing=new ManagementInspection(usb.Projects.Editor,id,temp.FullName,()=>++checks==1);
            const string numberedType="2900B060110111FE0743D6020110010003";
            var packets=string.Join('\n',">1100B060000011010080",
                ">1100B060000011010543D502011001","2900B060110111FE00C2",numberedType,">1100B0600000110100C2",
                ">1100B060000011010547D5020D1001","2900B060110111FE00C6",app.Replace("03D6","47D6"),
                ">1100B0600000110100C6",">1100B060000011010081");
            var stale=changing.Inspect(new(new CemiManagementFormat(),InspectionTask.编号连接设备信息,
                local,address,"",2,0,0,0,packets));
            all&=new PageCheck(numberedType).Verify("编号汇总时上下文失效",stale.State,0,stale.Report,usb.Tx,
                checks==2 && stale.State==请求被拒绝 && stale.Report.Contains("工程或固定引用已变化"));
            return all;
        }
        finally {temp.Delete(true);}
    }
}
