using System.Collections.Immutable;
using System.Xml.Linq;

namespace Knx.Projects;

// 只读来源证据。按展开名保留属性值，区分缺失、空值和显式覆盖，不保留 XML 树。
internal sealed class ObjectAttributes : IEquatable<ObjectAttributes>
{
    internal static readonly ObjectAttributes Empty = new();
    private readonly ImmutableDictionary<XName, string> _values;
    private readonly bool _hasContent;

    internal ObjectAttributes(XElement? element = null)
    {
        _values = element == null ? ImmutableDictionary<XName, string>.Empty :
            element.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name != "Id")
                .ToImmutableDictionary(a => a.Name, a => a.Value);
        _hasContent = element != null && (element.HasElements || !string.IsNullOrWhiteSpace(element.Value));
    }

    // M6 工程内嵌与独立产品的记录相等性同样按值比较，不能比较字典实例。
    public bool Equals(ObjectAttributes? other) => other != null && _hasContent == other._hasContent &&
        _values.Count == other._values.Count && _values.All(p => other._values.GetValueOrDefault(p.Key) == p.Value);
    public override bool Equals(object? obj) => obj is ObjectAttributes other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_hasContent, _values.Count);

    private static string? Effective(XName name, string? raw, ObjectAttributes definition)
    {
        if (name.Namespace != XNamespace.None) return raw;
        // 仅在同一定义提供了可核实的静态值时展开继承。其他字段不推断缺省值。
        string? inherited = definition._values.GetValueOrDefault(name);
        return name.LocalName switch
        {
            "ReadFlag" or "WriteFlag" or "CommunicationFlag" or "TransmitFlag" or
                "UpdateFlag" or "ReadOnInitFlag" => raw ?? (inherited is "Enabled" or "Disabled" ? inherited : null),
            "Priority" => raw ?? (inherited is "Low" or "High" or "Alert" ? inherited : null),
            "ObjectSize" or "DatapointType" or "Text" or "FunctionText" =>
                raw ?? (string.IsNullOrWhiteSpace(inherited) ? null : inherited),
            "MayRead" or "ReadFlagLocked" or "WriteFlagLocked" or "TransmitFlagLocked" or
                "UpdateFlagLocked" or "ReadOnInitFlagLocked" =>
                raw switch { "1" => "true", "0" => "false", _ => raw },
            _ => raw
        };
    }

    internal static string Differences(ObjectRef direct, ObjectRef expanded, Definition? definition)
    {
        var a = direct.Attributes;
        var b = expanded.Attributes;
        var differences = new List<string>();
        // 对直接构造的只读记录也保留原先的字段检查。
        if ((a == Empty || b == Empty) && direct with { Id = expanded.Id } != expanded)
            differences.Add("缺少一致的引用字段证据");
        int remaining = 4_000_000;
        if (a._hasContent || b._hasContent)
            differences.Add("引用包含未支持的子内容，无法核实等价性");
        static string Show(string? value) => value == null ? "缺失" :
            "“" + value.Replace("\\","\\\\").Replace("\r","\\r").Replace("\n","\\n").Replace("\t","\\t") + "”";
        foreach (var key in a._values.Keys.Union(b._values.Keys)
                     .OrderBy(k => k.NamespaceName, StringComparer.Ordinal).ThenBy(k => k.LocalName, StringComparer.Ordinal))
        {
            var left = a._values.GetValueOrDefault(key);
            var right = b._values.GetValueOrDefault(key);
            if (left == right) continue;
            if (definition != null && Effective(key, left, definition.Attributes) == Effective(key, right, definition.Attributes))
                continue;
            string? inherited = definition != null && (left == null || right == null)
                ? Effective(key, null, definition.Attributes) : null;
            // 先限制长命名空间和扩展属性展开，再拼接诊断文本。
            remaining -= key.NamespaceName.Length + key.LocalName.Length + (left?.Length ?? 0) +
                (right?.Length ?? 0) + (inherited?.Length ?? 0);
            if (remaining < 0) throw new InvalidDataException("引用冲突明细超限。");
            differences.Add($"{key} [{direct.Id}={Show(left)}, {expanded.Id}={Show(right)}]" +
                (inherited == null ? "" : $" 缺失侧继承 {Show(inherited)}"));
        }
        return string.Join("，", differences);
    }
}
