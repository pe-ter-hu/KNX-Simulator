namespace Knx.Core.Contracts;

// 无连接、无设备句柄的格式转换。收发两个方向的隧道序号相互独立。
public interface IManagementFormat
{
    string Name { get; }
    bool IndicationsOnly => false;
    byte[] Wrap(ReadOnlySpan<byte> request,byte channel,byte sequence);
    byte[] Unwrap(ReadOnlySpan<byte> packet,byte channel,byte sequence);
}
public sealed class CemiManagementFormat : IManagementFormat
{
    public string Name=>"cEMI";
    public byte[] Wrap(ReadOnlySpan<byte> request,byte channel,byte sequence)
    {
        if (ManagementCodec.Parse(request).Kind!=FrameKind.Request) throw new InvalidDataException("需要管理请求。");
        return request.ToArray();
    }
    public byte[] Unwrap(ReadOnlySpan<byte> packet,byte channel,byte sequence) => packet.ToArray();
}
