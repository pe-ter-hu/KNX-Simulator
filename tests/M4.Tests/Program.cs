using System.Runtime.CompilerServices;
using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;

namespace M4.Tests;

internal static partial class Program
{
    private static readonly List<(string Name, Func<Task> Run)> Tests = [];
    private static void Add(string name, Action action) => Tests.Add((name, () => { action(); return Task.CompletedTask; }));
    private static void Check(bool success, [CallerArgumentExpression(nameof(success))] string? expression = null)
    {
        if (!success) throw new InvalidOperationException(expression);
    }

    private static async Task<int> Main()
    {
        Add("M4-01 已知读写响应、时间差、优先级、确认分层", Known);
        Add("M4-01 异常 APDU、双重负载、受限帧不分发", Malformed);
        Add("M4-02 三类编解码、每个计数字节与百分比回转", RoundTrip);
        Add("M4-02 写入位宽、值域、精度和未知类型", Boundaries);
        Add("M4-03 名称快照、冲突、手选和撤销", Index);
        Tests.Add(("M4-03 在线两页隔离、旧会话同目标和后续报文", Sessions));
        RegisterDiagnostics();
        RegisterDesktop();
        RegisterConfirmationReview();
        int passed = 0;
        foreach (var (name, run) in Tests)
        {
            try { await run().WaitAsync(TimeSpan.FromSeconds(20)); passed++; Console.WriteLine($"通过  {name}"); }
            catch (Exception e) { Console.Error.WriteLine($"失败  {name}\n{e}"); }
        }
        Console.WriteLine($"M4 群组专项 {passed}/{Tests.Count}。合成输入及模拟接口。");
        return passed == Tests.Count ? 0 : 1;
    }

    private static OfflineWorkspace Samples(int count = 16, int capacity = 10_000)
    {
        var w = new OfflineWorkspace(new SampleSource(), capacity);
        Check(w.Open(Mode.Link, true, true));
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        Check(w.Advance(w.Current!, count));
        return w;
    }

    private static void Known()
    {
        var w = Samples();
        var g = w.Group.Visible();
        Check(g.Count == 12 && w.Bus.Count == 16 && w.Group.Errors == 3);
        Check(g[0].Frame.Service == Service.组读 && g[0].Interpretation.Value == "无值");
        Check(g[1] is { Source: "1.1.2", Target: "1/2/3", Frame.Service: Service.组响应, Interpretation.Value: "开" });
        Check(g[2].Frame.Apdu.AsSpan().SequenceEqual([(byte)0, (byte)0x80]) && g[2].Interpretation.Value == "关");
        Check(g[3].Frame.Repeated.Value == true && g[3].PreviousGap == TimeSpan.Zero);
        Check(g[4].Frame is { Priority.Value: Priority.低, HopCount.Value: 6, Service: Service.组写 } &&
            g[4].Interpretation is { SourceName: "调光面板", TargetName: "走廊亮度", Value: "100%" });
        Check(g[9].Frame.Kind == FrameKind.Request && g[9].Interpretation.Note == "历史请求");
        Check(w.Bus.Visible()[11].LinkResult == "链路肯定" && g.All(r => r.Frame.Kind != FrameKind.Confirmation));
        Check(g[10].Interpretation.Note == "独立状态报文" && g[10].Capture.Input.CorrelationId == "");
    }

    private static Frame Decode(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        var input = new Sample("X", 1, 0, Direction.RX, RawFormat.cEMI, [.. bytes], "", "", "");
        return FrameDecoder.Decode(new(new("L", Guid.NewGuid(), Origin.Offline, Mode.Link, 1,
            Capabilities.ForSample(Mode.Link)), 1, input, DateTimeOffset.Now, 0, "测试", 1000));
    }

    private static void Malformed()
    {
        foreach (var hex in new[] { "29", "2900BCE011010A030100", "2900BCE011010A03010001",
            "2900BCE011010A0302008101", "2900BCE011010A0302007F01", "2900BCE011010A0302000001",
            "2901FFBCE011010A03010081", "2900BCE111010A03010081", "2900BCE011010A0301008101" })
        {
            var frame = Decode(hex);
            Check(!frame.IsGroup && frame.Status != ParseStatus.完整 && frame.Error.Length > 0);
            Check(Convert.ToHexString(frame.Capture.Input.Bytes.AsSpan()) == hex);
        }
        var bad = Samples().Bus.Visible()[14];
        Check(!bad.Frame.IsGroup && bad.Frame.Repeated.Limited && bad.Interpretation.SourceName == "—");
        Check(GroupDpt.Decode(Decode("2900BCE011010A03010082"), "1.001") == ("HEX 00 82", "DPT位宽不符"));
        Check(GroupDpt.Decode(Decode("2900BCE011010A030300808001"), "5.010") == ("HEX 80 01", "DPT位宽不符"));
    }

    private static void RoundTrip()
    {
        for (int i = 0; i <= 255; i++)
        {
            var frame = Decode($"2900BCE011010A03020040{i:X2}");
            Check(GroupDpt.Decode(frame, "5.010") == ($"{i} 脉冲", ""));
            var percent = GroupDpt.Decode(frame, "5.001").Value.TrimEnd('%');
            var value = decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);
            Check(GroupDpt.TryEncodeWrite("5.001", value, 8, out var bytes) && bytes[2] == i);
            Check(GroupDpt.TryEncodeWrite("5.010", i, 8, out var count) && count.SequenceEqual(bytes));
        }
        foreach (int i in new[] { 0, 1 })
        {
            Check(GroupDpt.TryEncodeWrite("1.001", i, 1, out var b) && b.Length == 2 && b[1] == 128 + i);
            Check(GroupDpt.Decode(Decode($"2900BCE011010A0301008{i}"), "1.001").Value == (i == 1 ? "开" : "关"));
        }
    }

    private static void Boundaries()
    {
        foreach (var (id, value, bits) in new (string, decimal, int)[] {
            ("1.001", .1m, 1), ("1.001", -1, 1), ("5.001", -.01m, 8), ("5.001", 100.001m, 8),
            ("5.010", 256, 8), ("5.010", 1.5m, 8), ("5.010", 2, 1), ("", 0, 8), ("5.999", 0, 8),
            ("5.001", decimal.MaxValue, 8), ("5.001", decimal.MinValue, 8) })
            Check(!GroupDpt.TryEncodeWrite(id, value, bits, out var bytes) && bytes.IsEmpty);
        Check(GroupDpt.TryEncodeWrite("5.001", 50, 8, out var half) && half[2] == 128);
        Check(GroupDpt.Decode(Decode("2900BCE011010A03020080FF"), "5.999") == ("HEX FF", "DPT不支持"));
    }

    private static void Index()
    {
        var w = Samples();
        var original = w.Group.Visible()[6];
        Check(original.Interpretation is { Dpt: "冲突", Value: "HEX 80" });
        Check(w.SetSampleDpt(original, "5.010"));
        var info = w.Group.Visible()[6].Interpretation;
        Check(info.Value == "128 脉冲" && info.Discrepancy.Contains("5.001+5.010"));
        Check(!w.SetSampleDpt(original, "5.999") && w.SetSampleDpt(original, null));
        Check(w.Group.Visible()[6].Interpretation == original.Interpretation && w.Group.Errors == 3);
        Check(w.Bus.Visible()[6].Interpretation == original.Interpretation);
    }
}
