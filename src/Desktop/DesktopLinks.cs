using Knx.Core.Contracts;
using Knx.Ip;
using Knx.Routing;
using Knx.Tunneling;
using Knx.Usb;
using Knx.Usb.Windows;

namespace Knx.Desktop;

// 仅在启动装配处绑定具体驱动。枚举和连接均由用户明确触发。
internal sealed class DesktopLinks : ILinkProvider
{
    public static IManagementFormat[] OfflineFormats() => [new CemiManagementFormat(),
        new UsbAdapter.ManagementFormat(),new TunnelingAdapter.ManagementFormat(),new RoutingAdapter.ManagementFormat()];

    public IReadOnlyList<PortChoice> List(Transport kind) => kind == Transport.Usb
        ? WindowsHid.List() : LocalAddress.Enumerate().Select(address => address.Choice).ToArray();

    public ILinkAdapter Create(LinkOptions options) => options.Kind switch
    {
        Transport.Tunneling => new TunnelingAdapter(options),
        Transport.Routing => new RoutingAdapter(options),
        Transport.Usb => new UsbAdapter(WindowsHid.Open(options.LocalId)),
        _ => throw new NotSupportedException("未知接口。")
    };
}
