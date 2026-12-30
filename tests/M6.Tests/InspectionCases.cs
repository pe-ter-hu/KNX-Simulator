using Knx.Application;
using Knx.Core.Contracts;
using Knx.Projects;
using Knx.ViewModels;
using static Knx.Application.DiagnosticState;
using static Knx.Application.InspectionTask;

internal static partial class Program
{
    private static void InspectionCases()
    {
        int passed=0;
        void Pass(bool ok,string name)
        {
            Check(ok,name);
            Console.WriteLine($"离线管理通过 {++passed} · {name}");
        }
        string file=FilePath("报文核验.knxwork"),products=FilePath("离线诊断库");
        var editor=Manual(file);
        var snapshot=editor.Current!;
        var id=snapshot.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        var original=File.ReadAllBytes(file);
        bool allowed=true;
        var inspector=new ManagementInspection(editor,id,products,()=>allowed);
        const string dd="2900B060110111FE0303400701";
        const string prog="2900B0E011010000010140";
        const string sn="2900B0E0110100000B03DDAABBCC11223300000000";
        const string serial="AABBCC112233";
        const string write=">1100B0E0000000000D03DEAABBCC112233110200000000";
        const string after="2900B0E0110200000B03DDAABBCC11223300000000\n2900B060110211FE0303400701";
        const string history=prog+"\n"+sn+"\n"+write+"\n"+after;
        const string type="2900B060110111FE0703D6020110010003";
        const string app="2900B060110111FE0A03D6020D1001AABB000114";
        const string details="2900B060110111FE0B03D6000B1001AABBCC112233\n"+
            "2900B060110111FE0703D6000C1001AABB\n2900B060110111FE0603D60036100101\n"+type+"\n"+app;
        var input=new InspectionInput(new CemiManagementFormat(),在线检查与同线扫描,"1.1.254","1.1.2",serial,2,0,0,0,"");
        InspectionResult Run(InspectionTask task,string rows)=>inspector.Inspect(input with {Task=task,Packets=rows});
        Pass(inspector.Inspect(input).State==未执行,"空输入只生成预览");
        var range=Run(在线检查与同线扫描,dd);
        Pass(range.State==已响应 && range.Report.Contains("1/2") && range.Report.Contains("1.1.2 · 无记录"),"同线扫描不推断离线");
        Pass(Run(在线检查与同线扫描,dd+"\n"+dd).State==已响应,"同址相同描述符");
        Pass(Run(在线检查与同线扫描,dd+"\n"+dd[..^1]+"2").State==请求被拒绝,"描述符冲突");
        foreach(var bad in new[]{"1.2.2","1.1.0","1.1.254","1.1.256","1.1.02"})
            Pass(inspector.Inspect(input with {End=bad}).State==请求被拒绝,"地址边界 "+bad);
        Pass(inspector.Inspect(input with {Local="1.1.2"}).State==请求被拒绝,"接口占址");
        Pass(Run(在线检查与同线扫描,dd.Replace("11FE","11FD")).State==请求被拒绝,"错误接收地址");
        Pass(Run(在线检查与同线扫描,dd.Replace("1101","1103")).State==请求被拒绝,"越界源");
        Pass(Run(编程模式,prog).State==已响应,"单一候选");
        Pass(Run(编程模式,prog+"\n"+prog).State==请求被拒绝,"同址编程候选不能证明唯一");
        Pass(Run(编程模式,prog+"\n"+prog.Replace("1101","1102")).State==请求被拒绝,"多个编程地址");
        Pass(Run(序列号定位,sn).State==已响应,"按源地址核对序列号");
        Pass(Run(序列号定位,sn.Replace("112233","112234")).State==请求被拒绝,"错误身份");
        var info=Run(设备信息,details);
        Pass(info.State==已响应 && info.Report.Contains("版本 20（1.4）") && info.Report.Contains("厂家代码 AABB"),"对象类型与五字节版本");
        Pass(Run(设备信息,details.Replace(type+"\n","")).State==请求被拒绝,"缺少对象类型");
        Pass(Run(设备信息,details.Replace("10010003","10010004")).State==请求被拒绝,"错误应用对象");
        Pass(Run(设备信息,details+"\n"+app[..^1]+"5").State==请求被拒绝,"相反版本");
        Pass(Run(设备信息,details.Replace("100101\n","100103\n")).State==请求被拒绝,"编程保留位");
        Pass(Run(设备信息,details.Replace("AABBCC","00BBCC")).State==请求被拒绝,"属性身份不符");
        Pass(Run(设备信息,details.Replace("0B1001","0B1002")).State==请求被拒绝,"错误元素偏移");
        Pass(Run(设备信息,details.Replace("D6020D","D6030D")).State==请求被拒绝,"错误索引");
        Pass(Run(设备信息,details.Replace("03D6","43D6")).State==请求被拒绝,"编号应答不得混作无连接");
        Pass(Run(设备信息,"2900B060110111FE0503D6000B0001").State==请求被拒绝,"设备拒绝属性");
        const string open=">1100B060000011010080\n",close=">1100B060000011010081";
        const string read=">1100B060000011010543D5000B1001\n",ack="2900B060110111FE00C2\n";
        const string reply="2900B060110111FE0B43D6000B1001AABBCC112233\n",confirm=">1100B0600000110100C2\n";
        const string session=open+read+ack+reply+confirm+close;
        foreach(string sample in new[]{session, open+read+reply+ack+confirm+close,
            open+read+ack+reply+confirm+reply+confirm+close})
        {
            var value=Run(编号连接设备信息,sample);
            Pass(value.State==已响应 && value.Report.Contains("序列号 "+serial),"编号属性连接、确认次序与重复响应");
        }
        foreach(string bad in new[]{session[open.Length..],session[..^close.Length],session.Replace(ack,""),
            session.Replace(reply,""),session.Replace(confirm,""),session.Replace("FE00C2","FE00C6"),
            session.Replace("43D6","47D6"),session.Replace("43D5","47D5"),session.Replace("0B43D6000B","0B43D6000C"),
            session.Replace("110111FE","110211FE"),session.Replace("11010543","11020543"),
            session+reply,session.Replace(close,reply.Replace("112233","112234")+confirm+close)})
            Pass(Run(编号连接设备信息,bad).State==请求被拒绝,"编号连接拒绝不完整、跨目标、错序或冲突记录");
        var result=Run(改址记录复核,history);
        Pass(result.State==结果不确定 && result.Report.Contains("回读记录相符"),"身份和新址一致不替代旧址空闲证明");
        Pass(Run(改址记录复核,history.Replace(write,">1100B0E0000000000300C01102")).Report.Contains("回读记录相符"),"普通地址写记录");
        foreach(var bad in new[]{history.Replace("110200000000","110300000000"), history.Replace(write,write.Replace("AABB","FFFF")),
            history.Replace(prog,sn),history.Replace(sn,prog),history.Replace(write,write+"\n"+write),
            history+"\n"+dd,history.Replace(after,dd),history.Replace(after,""),history.Replace(write,">00")})
        {
            var check=Run(改址记录复核,bad);
            Pass(check.State==结果不确定 && !check.Report.Contains("回读记录相符"),"拒绝不完整或错误写入证据");
        }
        Pass(Run(改址记录复核,sn).State==请求被拒绝,"无已交付记录");
        Pass(Run(在线检查与同线扫描,"xyz").State==请求被拒绝,"畸形输入");
        Pass(inspector.Inspect(input,new CancellationToken(true)).State==用户取消,"取消");
        var vm=new InspectionViewModel(inspector,[new CemiManagementFormat()]){Local="1.1.254",Input=dd};
        vm.Analyze.Execute(null);
        string path=FilePath("报文核验.txt");
        vm.Pick=()=>path;
        vm.Export.Execute(null);
        Pass(File.ReadAllText(path).Contains(dd),"报告原始报文");
        var saved=File.ReadAllBytes(path);
        vm.Export.Execute(null);
        Pass(vm.Status.Contains("失败") && File.ReadAllBytes(path).SequenceEqual(saved),"报告不覆盖");
        vm.Input=prog;
        Pass(!vm.Export.CanExecute(null) && vm.Report=="","输入变化清除旧结论");
        allowed=false;
        Pass(inspector.Inspect(input).State==请求被拒绝,"工作区失效");
        allowed=true;
        Pass(!editor.Dirty && File.ReadAllBytes(file).SequenceEqual(original),"工程零变更");
        var package=FilePath("报文档案.knxprod");
        Fixture.Zip(package,("M-1/Hardware.xml",Fixture.ParameterXml()));
        var db=ProductLibrary.Open(products);
        db=db.Commit(db.PreviewImport(package),true);
        db=db.Commit(db.PreviewBind(snapshot,id,db.Entries.Single()),true,snapshot);
        Pass(inspector.Inspect(input).State==请求被拒绝,"固定引用变化");
        var pinned=new ManagementInspection(editor,id,products,()=>true);
        Pass(pinned.Inspect(input with {Task=设备信息,Packets=details}).State==请求被拒绝 &&
            db.Binding(snapshot,id)!=null,"厂家不符保留固定引用");
        editor.Open(file);
        Pass(pinned.Inspect(input).State==请求被拒绝,"重开快照隔离");
        Check(passed==65);
        Console.WriteLine($"M12 工程报文核验专项 {passed} 组");
    }
}
