using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Knx.Core.Contracts;
using Microsoft.Win32.SafeHandles;

namespace Knx.Usb.Windows;

// Windows x64 原生调用只在此项目。仅接受通过用途页及双向报告长度检查的 KNX 集合。
public sealed class WindowsHid : IHidDevice
{
    private readonly FileStream _file;
    public string Label { get; }

    private WindowsHid(SafeFileHandle handle, string label)
    {
        Label = label;
        _file = new FileStream(handle, FileAccess.ReadWrite, 1, isAsync: true);
    }

    public static IReadOnlyList<PortChoice> List()
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("仅支持 Windows x64。");
        Native.HidD_GetHidGuid(out var guid);
        var devices = Native.SetupDiGetClassDevsW(ref guid, 0, 0, 0x12);
        if (devices == -1) throw new Win32Exception();
        var found = new List<PortChoice>();
        try
        {
            for (uint i = 0; ; i++)
            {
                var info = new Native.InterfaceData { Size = Marshal.SizeOf<Native.InterfaceData>() };
                if (!Native.SetupDiEnumDeviceInterfaces(devices, 0, ref guid, i, ref info))
                {
                    if (Marshal.GetLastWin32Error() == 259) break;
                    throw new Win32Exception();
                }
                Native.SetupDiGetDeviceInterfaceDetailW(devices, ref info, 0, 0, out int size, 0);
                if (size < 8) throw new Win32Exception();
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(buffer, 8);
                    if (!Native.SetupDiGetDeviceInterfaceDetailW(devices, ref info, buffer, size, out _, 0)) continue;
                    string path = Marshal.PtrToStringUni(buffer + 4)!;
                    using var probe = Native.CreateFileW(path, 0, 3, 0, 3, 0, 0);
                    if (probe.IsInvalid || !IsKnx(probe)) continue;
                    var product = new StringBuilder(128);
                    Native.HidD_GetProductString(probe, product, 256);
                    var maker = new StringBuilder(128);
                    Native.HidD_GetManufacturerString(probe, maker, 256);
                    string name = $"{maker} {product}".Trim();
                    found.Add(new(path, $"{(name.Length == 0 ? "KNX HID" : name)} · {i + 1}"));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(devices); }
        return found.OrderByDescending(d => d.Label.Contains("ABB", StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private static bool IsKnx(SafeFileHandle handle)
    {
        if (!Native.HidD_GetPreparsedData(handle, out var data)) return false;
        try
        {
            return Native.HidP_GetCaps(data, out var caps) == 0x110000 &&
                caps is { Page: 0xFFA0, Usage: 1, Input: 64, Output: 64 };
        }
        finally { Native.HidD_FreePreparsedData(data); }
    }

    public static WindowsHid Open(string id)
    {
        var selected = List().SingleOrDefault(item => item.Id == id) ?? throw new IOException("指定 KNX USB 已移除或不支持。");
        var file = Native.CreateFileW(selected.Id, 0xC0000000, 0, 0, 3, 0x40000000, 0);
        try
        {
            if (file.IsInvalid) throw new Win32Exception();
            if (!IsKnx(file)) throw new IOException("USB HID 描述与所选接口不符。");
            return new(file, selected.Label);
        }
        catch { file.Dispose(); throw; }
    }

    public async ValueTask<byte[]> ReadAsync(CancellationToken token)
    {
        byte[] raw = new byte[64];
        int count = await _file.ReadAsync(raw.AsMemory(), token);
        if (count == 0) throw new EndOfStreamException("KNX USB 已移除。");
        return count == raw.Length ? raw : raw[..count];
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> report, CancellationToken token) => _file.WriteAsync(report, token);
    public ValueTask DisposeAsync() => _file.DisposeAsync();
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct InterfaceData { public int Size; public Guid InterfaceClass; public uint Flags; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    internal struct Caps { public ushort Usage, Page, Input, Output; }

    [DllImport("hid.dll")] internal static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] internal static extern byte HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")] internal static extern int HidP_GetCaps(nint data, out Caps caps);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint data);
    [DllImport("hid.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern byte HidD_GetProductString(SafeFileHandle file, StringBuilder output, int count);
    [DllImport("hid.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern byte HidD_GetManufacturerString(SafeFileHandle file, StringBuilder output, int count);
    [DllImport("setupapi.dll", SetLastError = true)]
    internal static extern nint SetupDiGetClassDevsW(ref Guid guid, nint enumerator, nint owner, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    internal static extern bool SetupDiEnumDeviceInterfaces(nint set, nint data, ref Guid guid, uint i, ref InterfaceData info);
    [DllImport("setupapi.dll", SetLastError = true)]
    internal static extern bool SetupDiGetDeviceInterfaceDetailW(nint set, ref InterfaceData info, nint buffer,
        int capacity, out int required, nint device);
    [DllImport("setupapi.dll")] internal static extern bool SetupDiDestroyDeviceInfoList(nint devices);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);
}
