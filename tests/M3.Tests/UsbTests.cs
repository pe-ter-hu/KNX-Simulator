using System.Threading.Channels;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Usb;

namespace M3.Tests;

internal static partial class Program
{
    private static readonly LinkOptions UsbOptions = new(Transport.Usb, "模拟");
    private static byte[] Padded(string bytes)
    {
        var result = new byte[64];
        Hex(bytes).CopyTo(result, 0);
        return result;
    }

    private sealed class Hid(string changed = "") : IHidDevice
    {
        private readonly Channel<byte[]> _input = Channel.CreateUnbounded<byte[]>();
        public string Label => "模拟 KNX HID";
        public List<byte[]> Writes { get; } = [];
        public bool Released;
        public void Receive(byte[] bytes) => Check(_input.Writer.TryWrite(bytes));
        public void Remove() => _input.Writer.TryComplete(new IOException("模拟 USB 拔出"));
        public ValueTask<byte[]> ReadAsync(CancellationToken token) => _input.Reader.ReadAsync(token);

        public ValueTask WriteAsync(ReadOnlyMemory<byte> report, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Check(!Released && report.Length == 64);
            Writes.Add(report.ToArray());
            if (changed == "无响应") return ValueTask.CompletedTask;
            switch (Writes.Count)
            {
                case 1:
                    Check(report.Span.SequenceEqual(Padded("011309000800010F01000001")));
                    Receive(Padded(changed == "仅EMI1" ? "01130B000800030F020000010001" : "01130B000800030F020000010004"));
                    break;
                case 2:
                    Check(report.Span.SequenceEqual(Padded("011309000800010F01000005")));
                    Receive(Padded(changed == "未激活" ? "01130A000800020F0200000501" : "01130A000800020F0200000503"));
                    break;
                case 3:
                    Check(report.Span.SequenceEqual(Padded("011309000800010F01000003")));
                    Receive(Padded(changed == "掉线" ? "01130A000800020F0200000300" : "01130A000800020F0200000301"));
                    break;
                case 4:
                    Check(report.Span.SequenceEqual(Padded("01130F0008000701030000FC000801341001")));
                    Receive(Padded(changed == "只听" ? "0113100008000801030000FB00080134100101" :
                        "0113100008000801030000FB00080134100100"));
                    break;
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() { Released = true; _input.Writer.TryComplete(); return ValueTask.CompletedTask; }
    }

    private static readonly byte[] HidInd = Padded("0113130008000B010300002900BCE011010A03010081");

    private static async Task UsbTraffic()
    {
        var device = new Hid();
        await using var w = new OnlineWorkspace(new Factory(() => new UsbAdapter(device)), UsbOptions);
        w.Connect();
        var s = await Ready(w);
        Check(s.Capabilities is { BusAck: Support.No, RawBusFrames: Support.No, LinkConfirmation: Support.Unknown });
        RecordBoth(w);
        Check(await w.SendAsync(new(s, Service.组写, "1/2/3", "5.001", 50, 8)) is { Submitted: true, ProtocolAck: null });
        Check(device.Writes[4].SequenceEqual(Padded("0113140008000C010300001100BCE000000A0302008080")));
        var damaged = HidInd.ToArray();
        damaged[1] = 0x15;
        device.Receive(damaged);
        device.Receive([1]);
        device.Receive(HidInd);
        device.Receive(Padded("0113130008000B010300002E00BDE011010A03010081"));
        device.Receive(Padded("0113130008000B010300002900BCE011010A03020081"));
        await Until(() => w.Bus.Count == 4);
        Check(w.Protocol.Errors == 2 && w.Group.Count == 2 && w.Bus.Errors == 2 && w.Rx == 3 && w.Tx == 1);
        var rows = w.Bus.Visible();
        Check(rows[1].Frame.ControlOffset == 13 && rows[1].Capture.RawLength == 64);
        Check(rows[1].Capture.Input.Bytes.SequenceEqual(HidInd) && rows[1].PhysicalAck == "接口未提供");
        Check(rows[2].Frame.LinkConfirmation.Value == false && rows[2].Confirmation == "链路否定");
        Check(rows[3].Frame.Source.Limited && rows[3].Frame.Repeated.Limited);
        Check(w.Group.Visible()[0].Capture.Key == rows[0].Capture.Key && rows[0].PreviousGap == null);
        await w.DisposeAsync();
        Check(device.Released && !(await w.SendAsync(new(s, Service.组读, "1/2/3"))).Submitted);
        Check(device.Writes.Count == 5);
    }

    private static async Task UsbRestrictions()
    {
        foreach (var option in new[] { "仅EMI1", "未激活", "掉线", "只听", "无响应" })
        {
            var device = new Hid(option);
            await using var w = new OnlineWorkspace(new Factory(() => new UsbAdapter(device, TimeSpan.FromMilliseconds(100))), UsbOptions);
            w.Connect();
            await Until(() => w.Status.State == ConnectionState.故障);
            Check(device.Released && device.Writes.Count <= 4 && w.Tx == 0 && w.Current == null);
            Check(!(await w.SendAsync(new(Model, Service.组读, "1/2/3"))).Submitted);
        }
    }

    private static async Task UsbRecovery()
    {
        var devices = new[] { new Hid(), new Hid(), new Hid() };
        int n = 0;
        var factory = new Factory(() => new UsbAdapter(devices[n++]));
        await using var w = new OnlineWorkspace(factory, UsbOptions, retryDelay: TimeSpan.FromMilliseconds(40));
        w.Connect();
        var first = await Ready(w);
        RecordBoth(w);
        devices[0].Receive(HidInd);
        await Until(() => w.Group.Count == 1);
        devices[0].Remove();
        await Until(() => w.Current != null && w.Recoveries == 1);
        var next = w.Current!;
        Check(devices[0].Released && first != next && w.Bus.Count == 1 && w.Rx == 0);
        Check(!(await w.SendAsync(new(first, Service.组读, "1/2/3"))).Submitted && devices[1].Writes.Count == 4);
        devices[1].Receive(HidInd);
        await Until(() => w.Group.Count == 2);
        var last = w.Group.Visible()[1];
        Check(last.PreviousGap == null && last.Capture.Sequence == 1 && last.Capture.Session == next);
        devices[1].Receive(Padded("01130A000800020F0400000300"));
        await Until(() => w.Current != null && w.Recoveries == 2);
        Check(devices[1].Released && w.LastFault.Contains("总线断开"));
        Check((await w.SendAsync(new(w.Current!, Service.组读, "1/2/3"))).Submitted);
        Check(devices[2].Writes[4].SequenceEqual(Padded("0113130008000B010300001100BCE000000A03010000")));
        await w.DisposeAsync();
        Check(devices.All(d => d.Released));
    }
}
