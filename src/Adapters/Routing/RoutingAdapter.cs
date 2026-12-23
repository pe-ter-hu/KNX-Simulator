using System.Net;
using System.Net.Sockets;
using Knx.Core.Contracts;
using Knx.Ip;
using static Knx.Core.Contracts.Support;

namespace Knx.Routing;

public sealed class RoutingAdapter(LinkOptions options,
    Func<string, LocalAddress>? resolve = null) : ILinkAdapter
{
    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private LocalAddress _local = null!;
    private IPEndPoint _group = null!;
    private LinkStream _stream = null!;
    private MulticastOption? _membership;
    private bool _joined;
    public bool Joined => _joined;

    public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (options.Kind != Transport.Routing) throw new ArgumentException("接口类型不符。");
        _local = (resolve ?? LocalAddress.Resolve)(options.LocalId);
        _group = KnxIp.Remote(options, true);
        if (options.RoutingSource != 0 && (options.RoutingSource & 255) == 0)
            throw new ArgumentException("路由源地址不能使用耦合器地址。");
        try
        {
            _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
            _socket.Bind(new IPEndPoint(IPAddress.Any, options.Port));
            _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, _local.Address.GetAddressBytes());
            _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
            _membership = new(_group.Address, _local.Address);
            _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, _membership);
            _joined = true;
        }
        catch (SocketException error)
        {
            throw new IOException($"{_local.Choice.Label} 加入 {_group} 失败。{error.Message}", error);
        }
        var send = options.RoutingSource == 0 ? No : Yes;
        var evidence = $"{_local.Choice.Label} 已加入 {_group}，远端可达性未知。" +
            (send == Yes ? $"源地址 {Frame.Individual(options.RoutingSource)}。" : "未指定物理源地址，仅接收。");
        log.Note(Arrival.Now(), Direction.Unknown, evidence, []);
        return Task.FromResult(new LinkProfile($"路由 {_local.Address} → {_group}",
            new(Yes, No, Yes, Yes, No, Yes, No, No, No, send, send, No), evidence));
    }

    public Task RunAsync(LinkStream stream, CancellationToken token)
    {
        _stream = stream;
        return KnxIp.RunPair(ReceiveAsync, WatchAsync, token);
    }

    private async Task WatchAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(token))
            if ((resolve ?? LocalAddress.Resolve)(options.LocalId).Index != _local.Index)
                throw new IOException("组播网卡已变更。");
    }

    private async Task ReceiveAsync(CancellationToken token)
    {
        byte[] buffer = new byte[65535];
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (true)
        {
            var result = await _socket.ReceiveMessageFromAsync(buffer.AsMemory(), SocketFlags.None, any, token);
            var at = Arrival.Now();
            token.ThrowIfCancellationRequested();
            if (!result.PacketInformation.Address.Equals(_group.Address) || result.PacketInformation.Interface != _local.Index)
                continue;
            if (result.RemoteEndPoint is IPEndPoint sender && sender.Port == options.Port &&
                sender.Address.Equals(_local.Address)) continue; // 排除本套接字的组播环回，不按报文内容去重。
            var raw = buffer.AsSpan(0, result.ReceivedBytes);
            var service = KnxIp.Service(raw);
            if (service == KnxIp.Route && raw.Length > 6 && raw[6] == 0x29)
                _stream.Deliver(at, Direction.RX, RawFormat.KnxNetIp, raw, 6, raw.Length - 6);
            else
                _stream.Protocol.Note(at, Direction.RX, $"非路由指示或封装异常 0x{service:X4}", raw,
                    service is 0 or KnxIp.Route or 0x0531);
        }
    }

    public async Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
    {
        if (!_joined || options.RoutingSource == 0) return new(false, "未入组或未指定物理源地址。");
        var link = request.Claim(_stream).ToArray();
        link[0] = 0x29;
        link[4] = (byte)(options.RoutingSource >> 8);
        link[5] = (byte)options.RoutingSource;
        var raw = KnxIp.Packet(KnxIp.Route, link);
        await _socket.SendToAsync(raw.AsMemory(), SocketFlags.None, _group, token);
        _stream.Deliver(Arrival.Now(), Direction.TX, RawFormat.KnxNetIp, raw, 6, link.Length);
        return new(true, "已交付组播套接字，无链路确认或物理 ACK 证据。");
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            if (_joined)
            {
                _joined = false;
                _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.DropMembership, _membership!);
            }
        }
        finally { _socket.Dispose(); }
        return ValueTask.CompletedTask;
    }
}
