using Knx.Application;
using Knx.Projects;
using static Knx.Application.DiagnosticState;

internal static partial class Program
{
    private sealed class PhaseTime : TimeProvider
    {
        public int Call, ExpireOn;
        public bool Active;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => !Active ? 0 : ++Call >= ExpireOn ? 60000 : 59999;
    }

    private static async Task ExpiryCases()
    {
        await RecheckExpiry();
        int passed = 1;
        var editor = Manual(FilePath("时限.knxwork"));
        var id = editor.Current!.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
        var identify = new DiagnosticRequest(DiagnosticStep.编程模式,DiagnosticPort.本机模拟,
            "1.1.1","1.1.1","1.1.2","SIM-01",true);
        var write = identify with {Step=DiagnosticStep.写入模拟地址};
        string products = FilePath("时限库");
        // 确认、查询开始、响应、重新识别后、意图落盘后、最后交付点。
        foreach (int edge in new[]{1,4,5,6})
        {
            string journal = FilePath("时限"+edge);
            var time = new PhaseTime { ExpireOn=edge };
            var lab = new DiagnosticLab(editor,id,products,journal,()=>true,clock:time);
            Check(await lab.RunAsync(identify,_=>true)==已响应);
            Check(await lab.RunAsync(write,_=>time.Active=true)==请求被拒绝 && lab.Writes==0 &&
                !lab.NeedsRecovery && time.Call==edge && lab.LastResult.Contains("过期"),lab.Report);
            if(edge>=5) Check(Directory.GetFiles(journal,"*.not-sent").Length==1);
            time.Active=false;
            int confirmations=0;
            Check(await lab.RunAsync(identify,_=>true)==已响应);
            Check(await lab.RunAsync(write,_=>{confirmations++;return true;})==回读确认成功 &&
                confirmations==1 && lab.Writes==1);
            Console.WriteLine($"F01 时限检查点 {edge} 零交付，重新预览确认后一次");
            passed++;
        }
        var fault = FilePath("拒绝落盘");
        File.WriteAllText(fault,"非目录");
        var broken = new DiagnosticLab(editor,id,products,fault,()=>true);
        Check(await broken.RunAsync(identify,_=>true)==已响应);
        Check(await broken.RunAsync(write,_=>true)!=回读确认成功 && broken.Writes==0 && File.ReadAllText(fault)=="非目录");
        passed++;
        var late = new LabTime();
        var noRenew = new DiagnosticLab(editor,id,products,FilePath("超期"),()=>true,clock:late);
        Check(await noRenew.RunAsync(identify,_=>true)==已响应);
        Check(await noRenew.RunAsync(write,_=>{late.Now=60001;return true;})==请求被拒绝 && noRenew.Writes==0);
        passed++;
        Console.WriteLine($"M12-F01 新增对照 {passed}/7");
    }
}
