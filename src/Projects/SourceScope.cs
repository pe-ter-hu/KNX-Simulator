namespace Knx.Projects;

// 只处理工程内的实例引用。产品及应用 ID 由各自的厂家链解析。
internal static class SourceScope
{
    internal static string? Key(string installation, string id, string kind)
    {
        if (id == "") return null;
        string prefix = installation + "_";
        if (id.StartsWith("P-", StringComparison.OrdinalIgnoreCase))
        {
            if (!id.StartsWith(prefix, StringComparison.Ordinal)) return null;
            id = id[prefix.Length..];
            if (!id.StartsWith(kind, StringComparison.Ordinal)) return null;
        }
        if (id.StartsWith(kind, StringComparison.Ordinal))
            return id.Length == kind.Length ? null : prefix + id;
        if (id.StartsWith("GA-", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("DI-", StringComparison.OrdinalIgnoreCase)) return null;
        return id; // 无显式作用域的既有局部 ID 只逐字匹配。
    }

    internal static Dictionary<string,string> Index(string installation, IEnumerable<string> ids, string kind, List<string>? diagnostics = null)
    {
        var index = new Dictionary<string,string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            var key = Key(installation, id, kind);
            if (key != null && !ambiguous.Contains(key) && index.TryAdd(key,id)) continue;
            string message = $"来源作用域 {installation} 与 {id} 不符或长短标识冲突。";
            // M9 拒绝矛盾的声明。M6 可继续查看原始字段，但歧义项不参与引用解析。
            if (diagnostics == null) throw new InvalidDataException(message);
            diagnostics.Add(message);
            if (key != null)
            {
                index.Remove(key);
                ambiguous.Add(key);
            }
        }
        return index;
    }
}
