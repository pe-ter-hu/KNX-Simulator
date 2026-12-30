using System.Net;
using System.Net.Sockets;
using Knx.Core.Contracts;
using Knx.Ip;
using static Knx.Core.Contracts.Support;

namespace Knx.Tunneling;

public sealed record TunnelTiming(TimeSpan Connect, TimeSpan Heartbeat, TimeSpan Response, TimeSpan Ack)
{
    public static TunnelTiming Default { get; } = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(1));
}

public sealed class TunnelingAdapter(LinkOptions options, TunnelTiming? timing = null,
    Func<string, LocalAddress>? resolve = null) : ILinkAdapter
{
    private readonly TunnelTiming _time = timing ?? TunnelTiming.Default;
    private readonly UdpClient _udp = new(AddressFamily.InterNetwork);
    private readonly CancellationTokenSource _broken = new();
    private IPEndPoint _control = null!, _data = null!;
    private byte[] _hpai = [];
    private byte _channel, _nextIn, _nextOut;
    private volatile bool _connected;
    private bool _received;
    private byte[]? _previousIncoming;
    private string _failure = "";
    private LinkStream _stream = null!;
    private ProtocolLog _log = null!;
    private volatile TaskCompletionSource<byte>? _heartbeat;
    private sealed record Pending(byte Sequence, TaskCompletionSource<byte> Completion);
    private volatile Pending? _pending;
    private static TaskCompletionSource<byte> Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task ControlAsync(ushort service, byte[] body, IPEndPoint target, CancellationToken token)
    {
        var raw = KnxIp.Packet(service, body);
        await _udp.SendAsync(raw, target, token);
        _log.Note(Arrival.Now(), Direction.TX, $"控制 0x{service:X4}", raw);
    }

    public async Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token)
    {
        if (options.Kind != Transport.Tunneling) throw new ArgumentException("接口类型不符。");
        _log = log;
        var local = (resolve ?? LocalAddress.Resolve)(options.LocalId);
        _control = KnxIp.Remote(options, false);
        _udp.Client.Bind(new IPEndPoint(local.Address, 0));
        _hpai = KnxIp.Hpai((IPEndPoint)_udp.Client.LocalEndPoint!);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(_time.Connect);
        try
        {
            await ControlAsync(KnxIp.Connect, [.. _hpai, .. _hpai, 4, 4, 2, 0], _control, wait.Token);
            while (true)
            {
                var result = await _udp.ReceiveAsync(wait.Token);
                var at = Arrival.Now();
                var raw = result.Buffer;
                if (!result.RemoteEndPoint.Equals(_control) || KnxIp.Service(raw) != KnxIp.Connected || raw.Length < 8)
                {
                    log.Note(at, Direction.RX, "忽略非预期连接响应。", raw, true);
                    continue;
                }
                log.Note(at, Direction.RX, "连接响应", raw, raw[7] != 0);
                if (raw[7] != 0) throw new IOException($"网关拒绝隧道，状态 0x{raw[7]:X2}。");
                if (raw.Length != 20 || raw[8] != 8 || raw[9] != 1 || raw[16] != 4 || raw[17] != 4)
                    throw new InvalidDataException("隧道响应 HPAI 或 CRD 不合法。");
                var host = new IPAddress(raw.AsSpan(10, 4));
                int port = raw[14] << 8 | raw[15];
                if (host.Equals(IPAddress.Any) && port == 0) _data = _control;
                else if (host.Equals(_control.Address) && port > 0) _data = new(host, port);
                else throw new InvalidDataException("数据端点不属于所选网关或端口无效。");
                _channel = raw[6];
                _connected = true;
                ushort address = (ushort)(raw[18] << 8 | raw[19]);
                string id=$"隧道 {_control} / {_channel}";
                return new(id,
                    new(Yes, No, Yes, Yes, No, Yes, Yes, No, No, Yes, Yes, No)
                    { Management=ManagementProfile.Passive(id,address,"仅核实隧道及 CRD 地址，未核实终端服务。") },
                    $"{local.Choice.Label} · 链路通道 {_channel} · 数据端点 {_data} · 分配地址 {Frame.Individual(address)}");
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("隧道连接响应超时。"); }
    }

    public async Task RunAsync(LinkStream stream, CancellationToken token)
    {
        _stream = stream;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, _broken.Token);
        try { await KnxIp.RunPair(ReceiveAsync, HeartbeatAsync, stop.Token); }
        catch (OperationCanceledException) when (_broken.IsCancellationRequested)
        { throw new IOException(_failure); }
    }

    private async Task HeartbeatAsync(CancellationToken token)
    {
        while (true)
        {
            await Task.Delay(_time.Heartbeat, token);
            for (int attempt = 1; ; attempt++)
            {
                var signal = _heartbeat = Signal();
                try
                {
                    await ControlAsync(KnxIp.State, [_channel, 0, .. _hpai], _control, token);
                    byte status = await signal.Task.WaitAsync(_time.Response, token);
                    if (status != 0) throw new IOException($"网关心跳拒绝 0x{status:X2}。");
                    break;
                }
                catch (TimeoutException)
                {
                    _log.Note(Arrival.Now(), Direction.Unknown, $"心跳超时 {attempt}/3", [], true);
                    if (attempt == 3) throw new IOException("连续三次心跳无响应。");
                }
                finally { _heartbeat = null; }
            }
        }
    }

    private async Task ReceiveAsync(CancellationToken token)
    {
        while (true)
        {
            var result = await _udp.ReceiveAsync(token);
            var at = Arrival.Now();
            token.ThrowIfCancellationRequested();
            var raw = result.Buffer;
            var service = KnxIp.Service(raw);
            var source = result.RemoteEndPoint;
            if (source.Equals(_control) && service == KnxIp.Alive && raw.Length == 8 && raw[6] == _channel &&
                _heartbeat is { } beat)
            {
                _log.Note(at, Direction.RX, "心跳响应", raw, raw[7] != 0);
                beat.TrySetResult(raw[7]);
                continue;
            }
            if (source.Equals(_control) && service == KnxIp.Disconnect && raw.Length == 16 &&
                raw[6] == _channel && raw[7] == 0 && raw[8] == 8 && raw[9] == 1)
            {
                _log.NoteRelease(at, new(ReleaseOutcome.对端发起, null, "网关主动断开。"), raw);
                _connected = false;
                await ControlAsync(KnxIp.Disconnected, [_channel, 0], _control, token);
                throw new IOException("网关已关闭隧道。");
            }
            if (source.Equals(_data) && raw.Length >= 10 && raw[6] == 4 && raw[7] == _channel)
            {
                byte sequence = raw[8];
                if (service == KnxIp.Ack && raw.Length == 10 && _pending is { } sent && sequence == sent.Sequence)
                {
                    _log.Note(at, Direction.RX, $"隧道应答 {sequence}", raw, raw[9] != 0, raw[9] == 0);
                    sent.Completion.TrySetResult(raw[9]);
                    continue;
                }
                if (service == KnxIp.Tunnel && raw.Length > 10 && raw[9] == 0)
                {
                    bool duplicate = _received && sequence == unchecked((byte)(_nextIn - 1));
                    if (duplicate || sequence == _nextIn)
                    {
                        // 确认发送失败也要保留已收数据。投递只做捕获和 TryWrite，不等待解析或 UI。
                        if (!duplicate)
                        {
                            _previousIncoming = raw;
                            _received = true;
                            _nextIn = unchecked((byte)(_nextIn + 1));
                            _stream.Deliver(Direction.RX, RawFormat.KnxNetIp, raw, 10, raw.Length - 10);
                        }
                        else if (!raw.AsSpan().SequenceEqual(_previousIncoming))
                        {
                            // 保留传输层确认，但让当前观察失效，不把相同序号的相反内容当作安全重复。
                            _log.Note(at,Direction.RX,"同隧道序号内容冲突，保留两份原始证据。",raw,true);
                            _log.Note(at,Direction.RX,"同序号原始记录",_previousIncoming!);
                        }
                        await ControlAsync(KnxIp.Ack, [4, _channel, sequence, 0], _data, token);
                        if (duplicate && raw.AsSpan().SequenceEqual(_previousIncoming)) _log.Note(at, Direction.RX, "重复序号，已重确认。", raw);
                        continue;
                    }
                }
            }
            _log.Note(at, Direction.RX, "忽略无效封装、端点、通道、服务或序号。", raw, true);
        }
    }

    public async Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
    {
        if (!_connected || _broken.IsCancellationRequested) return new(false, "隧道已失效。");
        var link = request.Claim(_stream);
        var item = _pending = new(_nextOut, Signal());
        var raw = KnxIp.Packet(KnxIp.Tunnel, [4, _channel, item.Sequence, 0, .. link]);
        bool submitted = false;
        try
        {
            await _udp.SendAsync(raw, _data, token);
            submitted = true;
            _stream.Deliver(Direction.TX, RawFormat.KnxNetIp, raw, 10, link.Length);
            byte ack = await item.Completion.Task.WaitAsync(_time.Ack, token);
            if (ack != 0) throw new IOException($"隧道应答拒绝 0x{ack:X2}。");
            _nextOut = unchecked((byte)(_nextOut + 1));
            return new(true, "收到隧道协议应答，链路确认与设备反馈另计。", true);
        }
        catch (Exception error) when (error is TimeoutException or IOException or SocketException or OperationCanceledException)
        {
            _failure = error is TimeoutException ? "隧道应答超时，交付结果未知。" : error.Message;
            _log.Note(Arrival.Now(), Direction.Unknown, _failure, [], true);
            _broken.Cancel();
            return new(submitted, _failure + "不重发用户命令。", error is IOException ? false : null);
        }
        finally { _pending = null; }
    }

    // 工作区已停止业务接收和心跳。仅此处读取断开响应，所有干扰报文共用同一个期限。
    private async Task DisconnectAsync(CancellationToken token)
    {
        await ControlAsync(KnxIp.Disconnect, [_channel, 0, .. _hpai], _control, token);
        while (true)
        {
            var result = await _udp.ReceiveAsync(token);
            var at = Arrival.Now();
            token.ThrowIfCancellationRequested();
            var raw = result.Buffer;
            if (!result.RemoteEndPoint.Equals(_control) || raw.Length != 8 ||
                KnxIp.Service(raw) != KnxIp.Disconnected || raw[6] != _channel)
            {
                _log.Note(at, Direction.RX, $"忽略 {result.RemoteEndPoint} 的非预期断开响应。", raw, true);
                continue;
            }
            byte status = raw[7];
            _log.NoteRelease(at, status == 0
                ? new(ReleaseOutcome.已确认, status, $"网关已确认释放通道 {_channel}。")
                : new(ReleaseOutcome.已拒绝, status, $"网关未确认释放通道 {_channel}，状态 0x{status:X2}。"), raw);
            return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_connected) return;
            _connected = false;
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await DisconnectAsync(wait.Token); }
            catch (OperationCanceledException) when (wait.IsCancellationRequested)
            {
                _log.NoteRelease(Arrival.Now(), new(ReleaseOutcome.超时, null,
                    $"断开响应超时，网关未确认释放通道 {_channel}。"), []);
            }
            catch (SocketException error)
            {
                _log.NoteRelease(Arrival.Now(), new(ReleaseOutcome.通信异常, null,
                    $"网关未确认释放通道 {_channel}，断开通信异常。{error.Message}"), []);
            }
        }
        finally { _udp.Dispose(); _broken.Dispose(); }
    }

    public sealed class ManagementFormat : IManagementFormat
    {
        public string Name=>"KNXnet/IP Tunneling";
        public byte[] Wrap(ReadOnlySpan<byte> request,byte channel,byte sequence) =>
            KnxIp.Packet(KnxIp.Tunnel,[4,channel,sequence,0,..new CemiManagementFormat().Wrap(request,channel,sequence)]);
        public byte[] Unwrap(ReadOnlySpan<byte> packet,byte channel,byte sequence)
        {
            if(KnxIp.Service(packet)!=KnxIp.Tunnel || packet.Length<=10 || packet[6]!=4 ||
                packet[7]!=channel || packet[8]!=sequence || packet[9]!=0)
                throw new InvalidDataException("隧道服务、通道、顺序或状态无效。ACK 不是设备响应。");
            return packet[10..].ToArray();
        }
    }
}
