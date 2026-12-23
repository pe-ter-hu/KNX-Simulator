using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Knx.Core.Contracts;

namespace Knx.Ip;

public sealed record LocalAddress(PortChoice Choice, IPAddress Address, int Index)
{
    public static IEnumerable<LocalAddress> Enumerate()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || !nic.Supports(NetworkInterfaceComponent.IPv4))
                continue;
            var properties = nic.GetIPProperties();
            foreach (var address in properties.UnicastAddresses.Select(x => x.Address))
                if (address.AddressFamily == AddressFamily.InterNetwork)
                    yield return new(new($"{nic.Id}|{address}", $"{nic.Name} · {address}"),
                        address, properties.GetIPv4Properties().Index);
        }
    }

    public static LocalAddress Resolve(string id) => Enumerate().SingleOrDefault(x => x.Choice.Id == id)
        ?? throw new IOException("指定网卡或 IPv4 地址不可用，未切换至其他网卡。");
}

public static class KnxIp
{
    public const ushort Connect = 0x0205, Connected = 0x0206, State = 0x0207, Alive = 0x0208,
        Disconnect = 0x0209, Disconnected = 0x020A, Tunnel = 0x0420, Ack = 0x0421,
        Route = 0x0530, Lost = 0x0531, Busy = 0x0532;

    public static IPEndPoint Remote(LinkOptions options, bool multicast)
    {
        if (!IPAddress.TryParse(options.Remote, out var address) || address.AddressFamily != AddressFamily.InterNetwork ||
            address.ToString() != options.Remote || options.Port is < 1 or > 65535)
            throw new ArgumentException("请指定完整 IPv4 地址和 1～65535 的 UDP 端口。");
        var b = address.GetAddressBytes();
        if (multicast ? b[0] is < 224 or > 239 : b[0] is 0 or >= 224 || b[3] == 255)
            throw new ArgumentException(multicast ? "目标不是 IPv4 组播地址，未加入。" : "请指定网关单播地址。");
        return new(address, options.Port);
    }

    public static byte[] Packet(ushort service, ReadOnlySpan<byte> body)
    {
        byte[] data = new byte[body.Length + 6];
        data[0] = 6;
        data[1] = 0x10;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), service);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), checked((ushort)data.Length));
        body.CopyTo(data.AsSpan(6));
        return data;
    }

    public static ushort Service(ReadOnlySpan<byte> data) =>
        data.Length >= 6 && data[0] == 6 && data[1] == 0x10 &&
        BinaryPrimitives.ReadUInt16BigEndian(data[4..]) == data.Length
            ? BinaryPrimitives.ReadUInt16BigEndian(data[2..]) : (ushort)0;

    public static byte[] Hpai(IPEndPoint ep) =>
        [8, 1, .. ep.Address.GetAddressBytes(), (byte)(ep.Port >> 8), (byte)ep.Port];

    // 网络控制与接收并行。任一路失败，都取消并等待另一路，以免遗留套接字任务。
    public static async Task RunPair(Func<CancellationToken, Task> receive, Func<CancellationToken, Task> watch,
        CancellationToken token)
    {
        using var pair = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task first = receive(pair.Token), second = watch(pair.Token);
        var done = await Task.WhenAny(first, second).ConfigureAwait(false);
        pair.Cancel();
        try { await Task.WhenAll(first, second).ConfigureAwait(false); }
        catch { await done.ConfigureAwait(false); throw; }
    }
}
