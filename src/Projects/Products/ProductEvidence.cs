using System.Xml.Linq;

namespace Knx.Projects;

// 完整映射摘要用于同版去重。换版单独比较去除已核实身份值后的映射和引用。
internal sealed record MappingEvidence(string? MediumTypes, string Structure)
{
    internal static MappingEvidence From(XElement source)
    {
        var pair = new XElement(source);
        var reference = pair.Elements(pair.Name.Namespace + "ApplicationProgramRef").Single();
        // ImportEvidence.Verify 已核对两个版本值以及 ID 之间的关系。
        // 保留版本属性是否存在，不能把缺省与显式声明视作等价。
        pair.Attribute("Id")!.Remove();
        reference.Attribute("RefId")!.Remove();
        foreach (var node in new[] { pair, reference })
            if (node.Attribute("ApplicationVersion") is { } version) version.Value = "#已核实版本";
        string? media = null;
        if (pair.Attribute("MediumTypes") is { } attribute)
        {
            var tokens = attribute.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || tokens.Distinct().Count() != tokens.Length)
                throw new InvalidDataException("映射 MediumTypes 为空或含有重复介质。");
            media = string.Join(" ", tokens.Order(StringComparer.Ordinal));
            attribute.Value = media;
        }
        return new(media,ProductPackage.Signature(pair));
    }

    internal string Difference(MappingEvidence other)
    {
        if (MediumTypes != other.MediumTypes)
            return $"硬件应用映射 MediumTypes 不同（{MediumTypes ?? "缺失"} → {other.MediumTypes ?? "缺失"}）";
        return Structure == other.Structure ? "" : "硬件应用映射或程序引用的属性、版本声明存在性或子结构不同";
    }
}

// 由落盘值重算。来源摘要不替代静态内容校验，文件名和容器摘要不参与跨包定义等价性。
internal static class ProductEvidence
{
    internal static string Program(ProductProgram program) => ProductPackage.Hash(new
    {
        program.SourceHash,program.Compatibility,program.Fields
    });

    internal static string Definition(ProductEntry entry) => ProductPackage.Hash(new
    {
        entry.Key,entry.MakerName,entry.Category,entry.Series,entry.Name,entry.Model,entry.OrderNumber,
        entry.HardwareName,entry.ProgramName,entry.RawVersion,entry.Schema,entry.HardwareHash,entry.ProductHash,
        entry.PairHash,entry.Mapping,entry.ProgramHash,entry.Limit
    });
}
