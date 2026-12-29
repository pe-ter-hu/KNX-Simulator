using Knx.Core.Contracts;
using static Knx.Core.Contracts.Support;

namespace Knx.Usb;

public interface IHidDevice : IAsyncDisposable
{
    string Label { get; }
    ValueTask<byte[]> ReadAsync(CancellationToken token);
    ValueTask WriteAsync(ReadOnlyMemory<byte> report, CancellationToken token);
}

// 仅单报告 KNX USB，读取接口特性与当前工作模式，不向设备写属性。
public sealed class UsbAdapter(IHidDevice device, TimeSpan? timeout = null) : ILinkAdapter
{
    private ProtocolLog _log = null!;
    private LinkStream _stream = null!;
    private readonly CancellationTokenSource _failed = new();
    private const byte Emi = 1, Features = 15, Cemi = 3;
    private static byte[] Pack(byte protocol, byte service, ReadOnlySpan<byte> body)
    {
        if (body.Length is 0 or > 53) throw new InvalidDataException("USB 仅支持单报告。");
        byte[] raw = new byte[64];
        raw[0] = 1;
        raw[1] = 0x13;
        raw[2] = (byte)(8 + body.Length);
        raw[4] = 8;
        raw[6] = (byte)body.Length;
        raw[7] = protocol;
        raw[8] = service;
        body.CopyTo(raw.AsSpan(11));
        return raw;
    }

    private static bool Valid(byte[] raw) => raw.Length == 64 && raw[0] == 1 && raw[1] == 0x13 &&
        raw[2] == 8 + raw[6] && raw[3] == 0 && raw[4] == 8 && raw[5] == 0 &&
        raw[6] is >= 1 and <= 53 && raw[9] == 0 && raw[10] == 0;

    private async Task<byte[]> QueryAsync(byte feature, CancellationToken token)
    {
        bool mode = feature == 0;
        var query = mode ? Pack(Emi, Cemi, [0xFC, 0, 8, 1, 0x34, 0x10, 1]) : Pack(Features, 1, [feature]);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(timeout ?? TimeSpan.FromSeconds(2));
        try
        {
            await device.WriteAsync(query, wait.Token);
            _log.Note(Arrival.Now(), Direction.TX, mode ? "读取通信模式" : $"读取特性 {feature}", query);
            while (true)
            {
                var raw = await device.ReadAsync(wait.Token);
                var at = Arrival.Now();
                wait.Token.ThrowIfCancellationRequested();
                bool valid = Valid(raw);
                _log.Note(at, Direction.RX, "USB 协商", raw, !valid);
                if (!valid) continue;
                var body = raw.AsSpan(11, raw[6]);
                CheckChange(raw, body);
                if (!mode && raw[7] == Features && raw[8] == 2 && body[0] == feature)
                    return body[1..].ToArray();
                if (mode && raw[7] == Emi && raw[8] == Cemi && body is [0xFB, 0, 8, 1, 0x34, 0x10, 1, var value])
                    return [value];
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException(mode ? "无法确认 USB 链路模式。" : $"USB 特性 {feature} 无响应。"); }
    }

    public async Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token)
    {
        _log = log;
        if (await QueryAsync(1, token) is not [_, var supported] || (supported & 4) == 0)
            throw new InvalidDataException("USB 未报告支持 cEMI。");
        if (await QueryAsync(5, token) is not [Cemi])
            throw new InvalidDataException("当前未激活 cEMI，未修改 USB 配置。");
        if (await QueryAsync(3, token) is not [1])
            throw new IOException("USB 未确认总线已连接。");
        if (await QueryAsync(0, token) is not [0])
            throw new InvalidDataException("当前不是链路模式，禁止主动读写。");
        string id=$"USB {device.Label}";
        return new(id, new(Yes, No, Yes, Yes, No, Yes, Unknown, No, Unknown, Yes, Yes, No)
            { Management=ManagementProfile.Passive(id,0,"仅核实单报告 cEMI 和链路模式，个体地址及权限未知。") },
            $"{device.Label} · 已读取 cEMI、总线连接及链路模式。仅单报告，确认以实收为准。");
    }

    private static void CheckChange(byte[] raw, ReadOnlySpan<byte> body)
    {
        if (raw[7] == Features && raw[8] is 2 or 4)
        {
            if (body[0] == 3 && body is not [3, 1]) throw new IOException("USB 报告总线断开。");
            if (body[0] == 5 && body is not [5, Cemi]) throw new IOException("当前未激活 cEMI。");
        }
    }

    public async Task RunAsync(LinkStream stream, CancellationToken token)
    {
        _stream = stream;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, _failed.Token);
        while (true)
        {
            var raw = await device.ReadAsync(stop.Token);
            var at = Arrival.Now();
            stop.Token.ThrowIfCancellationRequested();
            if (!Valid(raw))
            {
                _log.Note(at, Direction.RX, "无效、分片或不支持的 HID 报告。", raw, true);
                continue;
            }
            var body = raw.AsSpan(11, raw[6]);
            if (raw[7] == Emi && raw[8] == Cemi && body[0] is 0x29 or 0x2E)
                stream.Deliver(Direction.RX, RawFormat.UsbHid, raw, 11, body.Length);
            else
            {
                _log.Note(at, Direction.RX, "USB 控制或非链路报告", raw);
                CheckChange(raw, body);
                if (raw[7] == Emi && raw[8] == Cemi && (body[0] is 0x2B or 0xF0 ||
                    body is [0xFB, 0, 8, 1, 0x34, 0x10, 1, not 0]))
                    throw new IOException("USB 通信模式发生变化，重新识别。");
            }
        }
    }

    public async Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
    {
        if (_failed.IsCancellationRequested) return new(false, "USB 已失效。");
        var raw = Pack(Emi, Cemi, request.Claim(_stream).AsSpan());
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(timeout ?? TimeSpan.FromSeconds(2));
        try { await device.WriteAsync(raw, wait.Token); }
        catch { _failed.Cancel(); throw; }
        _stream.Deliver(Direction.TX, RawFormat.UsbHid, raw, 11, raw[6]);
        return new(true, "已写入 USB HID，链路确认和设备状态须独立观察。");
    }

    public async ValueTask DisposeAsync()
    {
        _failed.Dispose();
        await device.DisposeAsync();
    }

    public sealed class ManagementFormat : IManagementFormat
    {
        public string Name=>"KNX USB · cEMI 单报告";
        public byte[] Wrap(ReadOnlySpan<byte> request,byte channel,byte sequence) =>
            Pack(Emi,Cemi,new CemiManagementFormat().Wrap(request,channel,sequence));
        public byte[] Unwrap(ReadOnlySpan<byte> packet,byte channel,byte sequence)
        {
            if(packet.Length!=64 || !Valid(packet.ToArray()) || packet[7]!=Emi || packet[8]!=Cemi)
                throw new InvalidDataException("不是受支持的 USB cEMI 单报告。");
            return packet.Slice(11,packet[6]).ToArray();
        }
    }
}
