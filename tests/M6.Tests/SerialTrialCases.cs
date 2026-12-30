using Knx.Application;
using Knx.Core.Contracts;
using Knx.Projects;
using static Knx.Application.DiagnosticState;

internal static partial class Program
{
    private static void SerialTrialCases()
    {
        var file=FilePath("序列地址核验.knxwork");
        var editor=Manual(file);
        var id=editor.Current!.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        string Root()=>FilePath("地址事务"+Guid.NewGuid().ToString("N"));
        var library=Root();
        ManagementInspection Inspect()=>new(editor,id,library,()=>true);
        var trial=Inspect();
        int passed=0;
        void Pass(bool ok,string label)
        {
            Check(ok,label);
            Console.WriteLine($"离线地址事务通过 {++passed} · {label}");
        }
        const string sn="2900B0E0110100000B03DDAABBCC11223300000000";
        const string next="2900B0E0110200000B03DDAABBCC11223300000000";
        const string prog="2900B0E011010000010140";
        const string dd="2900B060110211FE0303400701";
        var before=new OfflineLineImage(sn,true,prog);
        var after=new OfflineLineImage(next,true,dd);
        var input=new InspectionInput(new CemiManagementFormat(),InspectionTask.改址记录复核,"1.1.254","1.1.2",
            "AABBCC112233",1,0,0,0,"1100B0E0000000000D03DEAABBCC112233110200000000");
        var root=Root();
        var ok=trial.VerifySerialWrite(root,input,()=>before,()=>after,x=>x.Contains(input.Serial));
        Pass(ok.State==回读确认成功 && !ok.Pending && Directory.GetFiles(root,"*.verified",SearchOption.AllDirectories).Length==1,
            "按独立原始字节核对，验证后隔离归档");
        foreach(var bad in new[]{before with {Complete=false}, before with {SerialResponses=sn+"\n"+next},
            before with {SerialResponses=sn+"\n"+next.Replace("112233","112234")},
            before with {AdditionalResponses=prog+"\n"+prog},before with {SerialResponses=next},
            before with {AdditionalResponses=prog.Replace("1101","1102")}})
        {
            var r=trial.VerifySerialWrite(Root(),input,()=>bad,()=>after,_=>true);
            Pass(r.State==请求被拒绝 && !r.Pending,"错误编程目标、冲突或清单不足");
        }
        foreach(var bad in new[]{input with {Packets=input.Packets.Replace("1102","1103")},
            input with {Serial="000000000000"},input with {End="1.2.2"},input with {End=input.Local}})
        {
            var r=trial.VerifySerialWrite(Root(),bad,()=>before,()=>after,_=>true);
            Pass(r.State==请求被拒绝 && !r.Pending,"目标内容、身份、线路或接口地址错误");
        }
        int calls=0;
        var changed=trial.VerifySerialWrite(Root(),input,()=>++calls==3 ? before with {Complete=false} : before,()=>after,_=>true);
        Pass(calls==3 && changed.State==请求被拒绝 && !changed.Pending,"最后核验目标变化");
        var clock=new LabTime();
        var late=trial.VerifySerialWrite(Root(),input,()=>before,()=>after,_=>{clock.Now=60000;return true;},clock:clock);
        Pass(late.State==请求被拒绝 && !late.Pending,"60 秒到界拒绝");
        Pass(trial.VerifySerialWrite(Root(),input,()=>before,()=>after,_=>false).State==未执行,"确认取消");
        var fault=Root();
        File.WriteAllText(fault,"保留");
        Pass(trial.VerifySerialWrite(fault,input,()=>before,()=>after,_=>true).State==请求被拒绝 &&
            File.ReadAllText(fault)=="保留","意图故障拒绝");
        foreach(var bad in new[]{after with {Complete=false},after with {SerialResponses=sn},
            after with {AdditionalResponses=dd.Replace("1102","1101")},after with {SerialResponses=next+"\n"+sn},
            after with {SerialResponses=next.Replace("112233","112234")},after with {AdditionalResponses=""}})
        {
            string folder=Root();
            var r=trial.VerifySerialWrite(folder,input,()=>before,()=>bad,_=>true);
            Check(r.State==结果不确定 && r.Pending,r.Evidence);
            var reopened=Inspect();
            var retry=reopened.VerifySerialWrite(folder,input,()=>before,()=>after,_=>true);
            Check(retry.State==需要人工恢复 && retry.Pending);
            var wrong=reopened.VerifySerialWrite(folder,input with {End="1.1.3"},()=>before,()=>after,_=>true,true);
            Check(wrong.Pending && wrong.State==需要人工恢复);
            var recovery=reopened.VerifySerialWrite(folder,input,()=>throw new Exception("恢复不得重走写操作"),()=>after,_=>true,true);
            Pass(recovery.State==回读确认成功 && !recovery.Pending && !recovery.Evidence.Contains("单次写入记录匹配"),
                "结果未知保留意图、重开拒绝与显式只读恢复");
        }
        using var stop=new CancellationTokenSource();
        var canceled=trial.VerifySerialWrite(Root(),input,()=>before,()=>{stop.Cancel();return after;},_=>true,token:stop.Token);
        Pass(canceled.State==结果不确定 && canceled.Pending,"交付后取消");
        var nested=trial.VerifySerialWrite(Root(),input,()=>before,()=>after,_=>
            trial.VerifySerialWrite(Root(),input,()=>before,()=>after,_=>true).State==请求被拒绝);
        Pass(nested.State==回读确认成功 && !editor.Dirty,"事务互斥与工程零变化");
        Check(passed==23);
        Console.WriteLine($"M12 序列地址离线事务 {passed}/23");
    }
}
