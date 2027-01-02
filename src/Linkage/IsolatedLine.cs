using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Linkage;

// 唯一写端在内部构造。用 M3 正式接口的内存替身做末端计数，调用者不能传入驱动或换绑在线工作区。
internal sealed class IsolatedLine : IAsyncDisposable
{
    private readonly Fixture _port = new();
    private readonly OnlineWorkspace _workspace;
    private LinkStream _stream = null!;
    public Session Session => _stream.Session;
    public int Calls { get; private set; }
    public int Claims => _port.Claims;
    public int Tx => _stream.Tx;
    public int Rx => _stream.Rx;
    public bool Current => ReferenceEquals(Session,_workspace.Current) && !_stream.Lifetime.IsCancellationRequested;
    internal SendResult Result { set => _port.Result = value; }

    private IsolatedLine() => _workspace = new(_port,new(Transport.Usb,"M15-memory"),maxRetries:0);
    public static async Task<IsolatedLine> OpenAsync(CancellationToken token)
    {
        var line = new IsolatedLine();
        try
        {
            line._workspace.Connect();
            line._stream = await line._port.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
            using var ready = CancellationTokenSource.CreateLinkedTokenSource(token);
            ready.CancelAfter(TimeSpan.FromSeconds(10));
            while (!line.Current) await Task.Delay(1,ready.Token).ConfigureAwait(false);
            line._workspace.Record(MonitorKind.Group,true);
            if (!line._workspace.Group.Recording) throw new InvalidOperationException("隔离接口未就绪");
            return line;
        }
        catch { await line.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public SendResult Send(GroupCommand request)
    {
        Calls++;
        // 仅固定内存端同步完成，真实适配器无法进入此路径。
        return _workspace.SendAsync(request).GetAwaiter().GetResult();
    }

    public MonitorRecord? Receive(byte[] cemi, DateTimeOffset time)
    {
        _stream.Deliver(new Arrival(time,System.Diagnostics.Stopwatch.GetTimestamp()),Direction.RX,
            RawFormat.cEMI,cemi,0,cemi.Length);
        _workspace.Change(_workspace.Group,static () => { });
        var key = new CaptureKey(Session.InterfaceId,Session.SessionId,(ulong)(Rx+Tx));
        return _workspace.Group.Find(key);
    }

    public ValueTask DisposeAsync() => _workspace.DisposeAsync();

    private sealed class Fixture : ILinkAdapter, ILinkProvider
    {
        public int Claims;
        public SendResult Result = new(true,"隔离替身已交付");
        public readonly TaskCompletionSource<LinkStream> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<PortChoice> List(Transport kind) => [];
        public ILinkAdapter Create(LinkOptions options) => this;
        public Task<LinkProfile> OpenAsync(ProtocolLog log,CancellationToken token) => Task.FromResult(
            new LinkProfile("M15-memory",Capabilities.ForSample(Mode.Link) with
                { GroupRead = Support.Yes, GroupWrite = Support.Yes, LinkConfirmation = Support.No },"隔离替身"));
        public Task RunAsync(LinkStream stream,CancellationToken token)
        {
            Ready.SetResult(stream);
            return Task.Delay(Timeout.Infinite,token);
        }
        public Task<SendResult> SendAsync(AuthorizedFrame request,CancellationToken token)
        {
            var stream = Ready.Task.Result;
            var bytes = request.Claim(stream);
            Claims++;
            if (Result.Submitted) stream.Deliver(Direction.TX,RawFormat.cEMI,bytes.AsSpan(),0,bytes.Length);
            return Task.FromResult(Result);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
