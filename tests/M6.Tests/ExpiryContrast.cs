using Knx.Application;

internal static partial class Program
{
    // 确认后第一次取时 59999，重识别开始第二次取时 60100。
    private sealed class EdgeTime : TimeProvider
    {
        public bool Confirmed;
        public int After;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => !Confirmed ? 0 : ++After == 1 ? 59999 : 60100;
    }

    private static async Task RecheckExpiry()
    {
        var editor = Manual(FilePath("F01.knxwork"));
        var clock = new EdgeTime();
        var id = editor.Current!.Data.Nodes.Single(n => n.Kind == Knx.Projects.Kind.设备).Id;
        var lab = new DiagnosticLab(editor,id,FilePath("产品"),FilePath("意图"),()=>true,clock:clock);
        var request = new DiagnosticRequest(DiagnosticStep.编程模式,DiagnosticPort.本机模拟,
            "1.1.1","1.1.2","1.1.2","SIM-01",true);
        Check(await lab.RunAsync(request,_=>true)==DiagnosticState.已响应);
        var result = await lab.RunAsync(request with {Step=DiagnosticStep.写入模拟地址},
            _=>clock.Confirmed=true);
        Console.WriteLine($"M12-F01 59999 → 60100 ms 结果 {result} 查询 {lab.Reads} 写入 {lab.Writes} 未决 {lab.NeedsRecovery}");
        Check(clock.After >= 2 && lab.Reads == 2 && result == DiagnosticState.请求被拒绝 &&
            lab.Writes==0 && !lab.NeedsRecovery);
    }
}
