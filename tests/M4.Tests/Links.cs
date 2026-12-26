using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace M4.Tests;

internal static partial class Program
{
    private static readonly byte[] Write = Convert.FromHexString("2900BCE011010A0302008080");
    private sealed class Links : ILinkProvider
    {
        public int Opens, Sends, Releases;
        public byte[]? Last;
        public LinkOptions? Options;
        public LinkStream Stream = null!;
        public Capabilities Caps = Capabilities.ForSample(Mode.Link) with { GroupRead = Support.Yes, GroupWrite = Support.Yes };
        public TaskCompletionSource Interruption = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Block { get; set; }
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("模拟", "验证用接口")];
        public ILinkAdapter Create(LinkOptions options)
        {
            Options = options;
            Interruption = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Opens++;
            return new Link(this);
        }
        public void Input(byte[]? bytes = null)
        {
            bytes ??= Write;
            Stream.Deliver(Direction.RX, RawFormat.cEMI, bytes, 0, bytes.Length);
        }
    }

    private sealed class Link(Links links) : ILinkAdapter
    {
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) =>
            Task.FromResult(new LinkProfile("模拟端口", links.Caps, "测试替身"));
        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            links.Stream = stream;
            return links.Interruption.Task.WaitAsync(token);
        }
        public async Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
        {
            var bytes = request.Claim(links.Stream);
            links.Sends++;
            links.Last = bytes.ToArray();
            links.Stream.Deliver(Direction.TX, RawFormat.cEMI, bytes.AsSpan(), 0, bytes.Length);
            if (links.Block != null) await links.Block.Task.WaitAsync(token);
            return new(true, "已提交模拟接口", true);
        }
        public ValueTask DisposeAsync() { links.Releases++; return ValueTask.CompletedTask; }
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; !done() && i < 500; i++) await Task.Delay(10);
        Check(done());
    }

    private static async Task Sessions()
    {
        var links = new Links();
        var data = new Dictionary<ushort, string> { [0x0A03] = "5.001" };
        await using var w = new OnlineWorkspace(links, new(Transport.Usb, "模拟"), retryDelay: TimeSpan.FromMilliseconds(30))
        {
            Index = new("工程 V1", new Dictionary<ushort, string> { [0x1101] = "设备 A" },
                new Dictionary<ushort, string> { [0x0A03] = "亮度 A" }, data)
        };
        data.Clear();
        w.Connect();
        await Until(() => w.Current != null);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        links.Input();
        await Until(() => w.Group.Count == 1);
        var first = w.Group.Visible()[0];
        Check(first.Interpretation is { SourceName: "设备 A", TargetName: "亮度 A", Value: "50.2%", IndexRevision: "工程 V1" });
        Check(w.SetSampleDpt(first, "5.010"));
        links.Input();
        await Until(() => w.Group.Count == 2);
        Check(w.Group.Visible().All(r => r.Interpretation.Value == "128 脉冲"));
        Check(w.Bus.Visible().All(r => r.Interpretation.Value == "50.2%"));
        var old = links.Stream;
        links.Interruption.TrySetResult();
        await Until(() => w.Current != null && !ReferenceEquals(w.Current, first.Capture.Session));
        old.Deliver(Direction.RX, RawFormat.cEMI, Write, 0, Write.Length);
        links.Input();
        await Until(() => w.Group.Count == 3);
        var last = w.Group.Visible()[2];
        Check(last.PreviousGap == null && last.Interpretation.Value == "50.2%" && w.Rx == 1);
        Check(!w.SetSampleDpt(first, "1.001") && w.SetSampleDpt(last, "1.001"));
        Check(w.Group.Visible()[0].Interpretation.Value == "128 脉冲" && w.Group.Visible()[2].Interpretation.Issue == "DPT位宽不符");
        Check(w.SetSampleDpt(last, null) && w.Group.Visible()[2].Interpretation.Value == "50.2%");
    }
}
