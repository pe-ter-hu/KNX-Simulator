using System.Collections.Immutable;
using System.Globalization;

namespace Knx.Projects;

public sealed record Binding(string DeviceId, Instance Instance, string Application, string DefinitionId,
    string Text, string Size, string Dpt, string Evidence, ImmutableArray<string> GroupIds, bool Complete);

public static class Associations
{
    // 工程内嵌产品优先。独立产品只能整套按引用匹配，不能跨版本拼接定义。
    public static ImmutableArray<Binding> Resolve(EtsFile project, EtsFile? catalog, List<string> warnings,
        CancellationToken token)
    {
        var groups = project.Groups.ToDictionary(g => g.Id);
        var result = ImmutableArray.CreateBuilder<Binding>();
        foreach (var d in project.Devices)
        {
            token.ThrowIfCancellationRequested();
            var source = project.Products.ContainsKey(d.ProductId) || project.Assignments.ContainsKey(d.AssignmentId)
                ? project : catalog;
            var product = source?.Products.GetValueOrDefault(d.ProductId);
            var assignment = source?.Assignments.GetValueOrDefault(d.AssignmentId);
            var app = assignment == null ? null : source?.Programs.GetValueOrDefault(assignment.Application);
            if (product == null || assignment?.Hardware != product.Hardware || app?.Manufacturer != product.Manufacturer)
                app = null;
            if (app == null) warnings.Add($"设备 {d.Id} 的产品或应用引用不完整。");
            foreach (var o in d.Objects)
            {
                token.ThrowIfCancellationRequested();
                var reference = app?.References.GetValueOrDefault(o.Reference)
                    ?? app?.References.GetValueOrDefault(app.Id + "_" + o.Reference);
                var def = reference == null ? null : app!.Definitions.GetValueOrDefault(reference.Base);
                if (def == null) warnings.Add($"设备 {d.Id} 对象 {o.Reference} 缺少定义。");
                var links = ImmutableArray.CreateBuilder<string>();
                foreach (var raw in o.Links)
                {
                    string id = raw.StartsWith("GA-", StringComparison.Ordinal) ? project.Installation + "_" + raw : raw;
                    if (groups.ContainsKey(id)) links.Add(id);
                    else warnings.Add($"对象 {o.Reference} 未找到组地址 {raw}。");
                }
                string First(params string?[] values) => values.FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "";
                string evidence = o.Dpt != "" ? "对象实例" : reference?.Dpt.Length > 0 ? "产品对象引用" :
                    def?.Dpt.Length > 0 ? "产品定义" : "";
                result.Add(new(d.Id, o, app?.Id ?? "", def?.Id ?? "", First(o.Text, reference?.Text, def?.Name),
                    First(reference?.Size, def?.Size), First(o.Dpt, reference?.Dpt, def?.Dpt), evidence,
                    links.Distinct().ToImmutableArray(), def != null));
            }
        }
        return result.ToImmutable();
    }

    public static string Normalize(string raw)
    {
        var parts = raw.Split('-');
        return parts is ["DPST", _, _] &&
            ushort.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var main) &&
            ushort.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var sub)
            ? FormattableString.Invariant($"{main}.{sub:D3}") : "未明确(" + raw + ")";
    }

    public static int? Width(string size)
    {
        var parts = size.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !ushort.TryParse(parts[0], out var n)) return null;
        return parts[1] switch { "Bit" or "Bits" => n, "Byte" or "Bytes" => n * 8, _ => null };
    }
}
