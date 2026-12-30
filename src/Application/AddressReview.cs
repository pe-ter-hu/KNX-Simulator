using System.Globalization;
using Knx.Projects;

namespace Knx.Application;

public enum DiagnosticPort { 本机模拟, Tunneling, Routing, USB, 离线回放, 监听独占 }
public enum DiagnosticStep { 在线检查, 线路扫描, 编程模式, 写入模拟地址, 恢复核对 }
public enum DiagnosticState
{
    未执行, 已响应, 未响应, 通信超时, 接口不支持, 请求被拒绝, 通信异常, 状态未知, 用户取消,
    执行失败, 可能已执行, 回读确认成功, 结果不确定, 需要人工恢复
}

public sealed record DiagnosticRequest(DiagnosticStep Step, DiagnosticPort Port, string Start, string End,
    string NewAddress, string ExpectedSerial, bool Authorized);

public sealed record DeviceReading(int Number, string Serial, bool Programming, ProductKey? Product = null)
{
    public string Describe(string line) =>
        $"{line}.{Number} · 序列号 {(Serial.Length==0?"未知":Serial)} · 编程模式 {(Programming?"开":"关")} · "+
        (Product is {} p ? $"厂家 {p.Maker} · 产品 {p.Product} · 应用 {p.Application} v{p.Version}" :
            "厂家、型号、描述、应用及版本未知");
}

// 当前仅允许常规线路终端的演练子集。不将演练限制解释为其他设备的 KNX 通用规则。
public sealed class AddressReview
{
    public CheckedProject Snapshot { get; }
    public Node Device { get; }
    public string Line { get; }
    public string Original => $"{Line}.{Device.Number}";
    public string Target => $"{Snapshot.Data.Name} r{Snapshot.Data.Revision} · {Snapshot.Data.Id}\n"+
        $"{Snapshot.PathOf(Device)} · {Device.Id} · 工程地址 {Original}\n"+
        $"工程产品依据 {ExpectedProduct?.ToString() ?? (Imported ? "导入来源，待核实" : "无固定版本")}";
    public ProductKey? ExpectedProduct { get; }
    public bool Imported { get; }
    private readonly Dictionary<int,Node> _registered;

    public AddressReview(CheckedProject snapshot, Guid device, ProductKey? pinned)
    {
        Snapshot = snapshot;
        Device = snapshot.Get(device);
        if (Device.Kind != Kind.设备) throw new InvalidOperationException("请选择工程设备。");
        int address = snapshot.Address(Device);
        Line = $"{address >> 12}.{address >> 8 & 15}";
        ExpectedProduct = snapshot.Data.Configuration(device)?.Key ?? pinned;
        Imported = snapshot.Data.Links.Any(x => x.Device == device);
        _registered = snapshot.Data.Nodes.Where(n => n.Kind == Kind.设备 && n.Parent == Device.Parent)
            .ToDictionary(n => n.Number);
    }

    public int Parse(string value)
    {
        if (value?.Split('.') is not [var area,var line,var end] || $"{area}.{line}" != Line ||
            !int.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
            number is < 1 or > 253 || end != number.ToString(CultureInfo.InvariantCulture) ||
            area == "0" || line == "0")
            throw new InvalidOperationException($"仅演练普通非零区域及线路 {Line}.1～253，254 为模拟接口，其他地址不支持。");
        return number;
    }

    public string Compare(int number, IReadOnlyList<DeviceReading> replies, string expectedSerial)
    {
        if (replies.Count > 1) return "多个候选设备，地址冲突";
        if (replies.Count == 0) return _registered.ContainsKey(number) ? "工程存在但设备未确认" : "无响应，不能证明空闲";
        var reading = replies[0];
        if (reading.Serial.Length == 0 || string.IsNullOrWhiteSpace(expectedSerial)) return "证据不足";
        if (reading.Serial == expectedSerial && reading.Number != Device.Number) return "物理地址不一致";
        if (!_registered.TryGetValue(number,out var node)) return "模拟设备未在工程登记";
        if (node.Id != Device.Id) return "其他工程设备，证据不足";
        if (reading.Serial != expectedSerial) return "设备身份不一致";
        if (ExpectedProduct != null && reading.Product != null && reading.Product != ExpectedProduct)
            return "产品版本不一致";
        if ((ExpectedProduct != null && reading.Product == null) || Imported && ExpectedProduct == null)
            return "产品证据不足";
        return "模拟身份与工程地址一致，未绑定实物";
    }

    internal int ParseLocal(string value) => value==Line+".254" ? 254 : Parse(value);
    internal string Registration(int number) => _registered.ContainsKey(number) ? "工程已登记" : "工程未登记";

    public void CheckDestination(int number)
    {
        if (number == Device.Number) throw new InvalidOperationException("新旧地址相同。");
        if (_registered.TryGetValue(number,out var other))
            throw new InvalidOperationException($"工程地址冲突 · {other.Name} · {other.Id}");
    }

    public static string Restriction(DiagnosticPort port) => port switch
    {
        DiagnosticPort.本机模拟 => "",
        DiagnosticPort.监听独占 or DiagnosticPort.离线回放 => "只读来源或独占监听，禁止主动操作。",
        _ => $"{port} 未核实个体探测、身份、编程模式、地址写入和回读能力，拒绝全部管理操作。"
    };
}
