using System.Globalization;
using System.Xml.Linq;

namespace Knx.Projects;

// 仅保存 M9 核对所需的声明，不改变只读文件模型及本地工程格式。
internal sealed class ImportEvidence
{
    private readonly Dictionary<string,(string? Number, string? RawVersion)> _programs = [];
    private readonly Dictionary<string,(string? Pair, string? Reference)> _versions = [];

    internal void Observe(string id, XElement element)
    {
        if (element.Name.LocalName == "ApplicationProgram")
            _programs[id] = ((string?)element.Attribute("ApplicationNumber"), (string?)element.Attribute("ApplicationVersion"));
        else
            _versions[id] = ((string?)element.Attribute("ApplicationVersion"),
                (string?)element.Element(element.Name.Namespace + "ApplicationProgramRef")?.Attribute("ApplicationVersion"));
    }

    // Schema 20 ApplicationVersion 为 xs:unsignedByte。只比较数值，原文字留在来源记录。
    internal static bool Version(string text, out byte value) =>
        byte.TryParse(text.Trim(' ', '\t', '\n', '\r'), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    internal string Verify(Device device, XElement xml, Product? product, Assignment? pair, EtsProgram? app)
    {
        if (product == null || pair == null || pair.Hardware != product.Hardware || app == null ||
            app.Manufacturer != product.Manufacturer || pair.Application != app.Id)
            return "产品、硬件或应用引用不完整，应用版本无法确认";
        var (number, rawVersion) = _programs[app.Id];
        if (rawVersion == null) return "应用版本缺失";
        if (!Version(rawVersion, out byte version)) return $"应用版本非法 “{app.Version}”";
        if (xml.Attribute("ApplicationProgramRefId") is { } declared && declared.Value.Trim() != app.Id)
            return $"应用标识冲突 {declared.Value} 与 {app.Id}";

        var claims = _versions[device.AssignmentId];
        foreach (var (source, raw) in new[] { ("设备", (string?)xml.Attribute("ApplicationVersion")),
                     ("硬件关联", claims.Pair), ("程序引用", claims.Reference) })
        {
            if (raw == null) continue;
            if (!Version(raw, out byte v)) return $"{source}应用版本非法 “{raw}”";
            if (v != version) return $"{source}应用版本冲突 {raw} 与 {app.Version}";
        }

        // Test2 这一类长 ID 中，应用与硬件映射分别携带十六进制的应用号、版本和后缀。
        // 不从 APP、HP 等无编码的局部 ID 猜测版本。
        ushort declaredNumber = 0;
        if (number != null && !ushort.TryParse(number.Trim(), NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out declaredNumber))
            return "应用号非法，应用版本无法确认";
        string? suffix = null;
        foreach (var (id,marker,owner) in new[] { (app.Id,"_A-",app.Manufacturer), (pair.Id,"_HP-",pair.Hardware) })
        {
            int separator = id.IndexOf(marker,StringComparison.Ordinal);
            if (separator < 0) continue;
            var code = id[(separator + marker.Length)..];
            string[] parts = code.Split('-');
            if (id[..separator] != owner || parts.Length != 3 || parts[0].Length != 4 ||
                parts[1].Length != 2 || parts[2].Length != 4 || !parts[2].All(char.IsAsciiHexDigit) ||
                !ushort.TryParse(parts[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var key) ||
                !byte.TryParse(parts[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v))
                return $"标识 {id} 的应用版本无法确认";
            if (version != v || suffix != null && suffix != code ||
                number != null && declaredNumber != key)
                return $"标识 {id} 与应用号、映射或版本冲突";
            suffix = code;
        }
        return "";
    }

    internal static string DeviceProblem(XElement xml, ushort? address)
    {
        string? type = (string?)xml.Attribute("Type");
        string? coupler = (string?)xml.Attribute("IsCoupler"), port = (string?)xml.Attribute("IsInterface");
        static bool Invalid(string? s) => s is not (null or "true" or "1" or "false" or "0");
        bool c = coupler is "true" or "1", i = port is "true" or "1";
        string flags = $"Type=“{type ?? "缺省"}” IsCoupler=“{coupler ?? "缺省"}” IsInterface=“{port ?? "缺省"}”";
        if (Invalid(coupler) || Invalid(port)) return $"特殊设备标志非法 {flags}";
        if (c && i || type == "Device" && (c || i) ||
            type == "Interface" && (c || port != null && !i) || type == "Coupler" && (i || coupler != null && !c))
            return $"设备类型或标志冲突 {flags}";
        if (i || c || type is not (null or "Device")) return $"不支持的特殊设备 {flags}";
        if (address == null) return "缺少物理地址";
        if ((address & 255) == 0) return "设备号 0，不能作为普通设备";
        return "";
    }
}
