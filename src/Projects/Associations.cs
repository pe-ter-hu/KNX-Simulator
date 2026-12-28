using System.Collections.Immutable;
using System.Globalization;

namespace Knx.Projects;

public sealed record Binding(string DeviceId, Instance Instance, string Application, string DefinitionId,
    string Text, string Size, string Dpt, string Evidence, ImmutableArray<string> GroupIds, bool Complete)
{
    internal ObjectRef? Resolved { get; init; }
    public string Conflict { get; init; } = "";
}

public static class Associations
{
    private static string Compare(EtsProgram embedded, EtsProgram external)
    {
        if (embedded.Manufacturer != external.Manufacturer || embedded.Id != external.Id)
            return "应用身份冲突";
        if (!ImportEvidence.Version(embedded.Version, out var a) || !ImportEvidence.Version(external.Version, out var b) || a != b)
            return "应用版本冲突或版本缺失";
        if (embedded.Definitions.Count != external.Definitions.Count ||
            embedded.References.Count != external.References.Count ||
            embedded.Definitions.Any(x => x.Value != external.Definitions.GetValueOrDefault(x.Key)) ||
            embedded.References.Any(x => x.Value != external.References.GetValueOrDefault(x.Key)))
            return "应用对象定义冲突";
        return "";
    }

    internal static (ObjectRef? Reference, Definition? Definition, string Conflict) Lookup(EtsProgram? app, string id)
    {
        if (app == null) return (null, null, "");
        var direct = app.References.GetValueOrDefault(id);
        string prefix = app.Id + "_";
        // 显式长引用只查该完整 ID。局部引用同时核对直接候选与本应用展开候选。
        var expanded = id.StartsWith(prefix, StringComparison.Ordinal) ? null :
            app.References.GetValueOrDefault(prefix + id);
        var reference = direct ?? expanded;
        var definition = reference == null ? null : app.Definitions.GetValueOrDefault(reference.Base);
        if (direct != null && expanded != null)
        {
            static string Describe(ObjectRef r) => $"{r.Id} → {r.Base} (DPT {r.Dpt} 位宽 {r.Size} 文本 {r.Text})";
            bool same = direct.Base == expanded.Base;
            string reason = !same ? "定义不同" : definition == null ? "无可验证定义" : "";
            string fields = ObjectAttributes.Differences(direct, expanded, same ? definition : null);
            if (fields != "") reason += (reason == "" ? "" : "，") + "覆盖属性无法确认等价，" + fields;
            if (reason != "")
                return (null, null, $"应用 {app.Id} 引用歧义，{Describe(direct)} 与 {Describe(expanded)}，{reason}");
        }
        return (reference, definition, "");
    }

    // 工程内嵌产品优先。独立产品只能整套按引用匹配，不能跨版本拼接定义。
    public static ImmutableArray<Binding> Resolve(EtsFile project, EtsFile? catalog, List<string> warnings,
        CancellationToken token)
    {
        var groups = SourceScope.Index(project.Installation, project.Groups.Select(g => g.Id), "GA-", warnings);
        var result = ImmutableArray.CreateBuilder<Binding>();
        long ambiguityBudget = 4_000_000;
        var checkedPrograms = new Dictionary<string, string>();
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
            // 仅有应用文件、没有内嵌硬件链时，也不能忽略工程给出的同 ID 定义。
            EtsProgram? alternative = null;
            string conflict = "";
            if (source == catalog && app != null && project.Programs.TryGetValue(app.Id, out var embedded))
            {
                if (!checkedPrograms.TryGetValue(app.Id, out var comparison))
                    checkedPrograms.Add(app.Id, comparison = Compare(embedded, app));
                conflict = comparison;
                if (conflict != "")
                {
                    alternative = app;
                    warnings.Add($"设备 {d.Id} 的{conflict}，保留候选，不自动解释。");
                }
                app = embedded;
            }
            if (app == null) warnings.Add($"设备 {d.Id} 的产品或应用引用不完整。");
            foreach (var o in d.Objects)
            {
                token.ThrowIfCancellationRequested();
                var (reference, def, ambiguity) = Lookup(app, o.Reference);
                // 警告会按实例及其组地址展开，避免异常输入重复放大属性明细。
                ambiguityBudget -= (1L + o.Links.Length) * ambiguity.Length;
                if (ambiguityBudget < 0) throw new InvalidDataException("对象引用歧义明细超限。");
                string problem = ambiguity == "" ? conflict : ambiguity;
                if (app != null && problem == "" && !ImportEvidence.Version(app.Version, out _))
                    problem = $"应用 {app.Id} 版本缺失或非法";
                if (SourceScope.Key(project.Installation,d.Id,"DI-") == null)
                    problem = $"设备 {d.Id} 不属于当前作用域 {project.Installation}";
                if (problem != "" && problem != conflict) warnings.Add($"设备 {d.Id} 对象 {o.Reference} 的{problem}。");
                if (problem == "" && def == null) warnings.Add($"设备 {d.Id} 对象 {o.Reference} 缺少定义。");
                var links = ImmutableArray.CreateBuilder<string>();
                foreach (var raw in o.Links)
                {
                    var key = SourceScope.Key(project.Installation, raw, "GA-");
                    if (key != null && groups.TryGetValue(key, out var id)) links.Add(id);
                    else warnings.Add($"对象 {o.Reference} 未找到组地址 {raw}。");
                }
                string First(params string?[] values) => values.FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "";
                string evidence = o.Dpt != "" ? "对象实例" : reference?.Dpt.Length > 0 ? "产品对象引用" :
                    def?.Dpt.Length > 0 ? "产品定义" : "";
                string dpt = First(o.Dpt, reference?.Dpt, def?.Dpt);
                if (alternative != null)
                {
                    var other = Lookup(alternative, o.Reference);
                    dpt = string.Join(" ", new[] { o.Dpt, reference?.Dpt, def?.Dpt, other.Reference?.Dpt,
                        other.Definition?.Dpt }.Where(x => !string.IsNullOrEmpty(x)).Distinct());
                    evidence = $"工程内嵌 {app!.Version} / 独立产品 {alternative.Version}";
                }
                result.Add(new(d.Id, o, app?.Id ?? "", def?.Id ?? "", First(o.Text, reference?.Text, def?.Name),
                    First(reference?.Size, def?.Size), dpt, evidence,
                    links.Distinct().ToImmutableArray(), def != null && problem == "") { Conflict = problem, Resolved = reference });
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
