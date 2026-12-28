using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Knx.Projects;

public sealed record ProductKey(string Maker, string Hardware, string HardwareVersion, string Product,
    string Assignment, string Application, byte Version);

public sealed record ProductEntry(ProductKey Key, string MakerName, string Category, string Series,
    string Name, string Model, string OrderNumber, string HardwareName, string ProgramName, string RawVersion,
    string Source, string Digest, string Schema, string HardwareHash, string ProductHash, string PairHash,
    string ProgramHash, string Fingerprint, string Limit)
{
    [System.Text.Json.Serialization.JsonInclude]
    internal MappingEvidence? Mapping { get; init; }
    public string Status => Limit.Length == 0 ? "静态可绑定" : "仅供查看";
    public string Manufacturer => Key.Maker + " · " + MakerName;
    public string Identity => $"{OrderNumber} · {Key.Product} · {Key.Application} v{Key.Version} · {Key.Assignment}";
    public string Label => $"{Name} · {Key.Maker} · {Identity}";
    public bool Matches(string text) => new[] {Label, Model, HardwareName, Key.Hardware, Manufacturer, Category,
        ProgramName, Series}.Any(s => s.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed record StaticField(string Kind, string Id, string Reference, string Attributes);
public sealed record ProductProgram(string Hash, string Compatibility, ImmutableArray<StaticField> Fields)
{
    public string? SourceHash { get; init; }
}
internal sealed record ProductPackage(EtsFile Source, ImmutableArray<ProductEntry> Entries,
    ImmutableArray<ProductProgram> Programs)
{
    internal static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static string Value(XElement e, string name)
    {
        string s = ((string?)e.Attribute(name) ?? "").Trim();
        if (s.Length > 512 || s.Any(char.IsControl)) throw new InvalidDataException($"产品字段 {name} 超限。");
        return s;
    }

    // 保留展开名、缺失与空值的区别。指纹还包括未建模子树，不根据字段子集断言等价。
    private static string Attributes(XElement e) => string.Join(" ", e.Attributes()
        .Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.ToString(), StringComparer.Ordinal)
        .Select(a => $"{a.Name}=\"{System.Security.SecurityElement.Escape(a.Value)}\""));

    internal static string Signature(XElement e)
    {
        // ZIP 时间、文件名和 XML 属性声明顺序均不参与产品身份。元素顺序及所有未知内容仍参与比较。
        var normalized = new XElement(e);
        foreach (var element in normalized.DescendantsAndSelf())
        {
            var attributes = element.Attributes().OrderBy(a => a.Name.ToString(),StringComparer.Ordinal).ToArray();
            element.ReplaceAttributes(attributes);
        }
        return Hash(normalized.ToString(SaveOptions.DisableFormatting));
    }

    private static ProductProgram Inspect(EtsProgram app, XElement xml, CancellationToken token, out string limit)
    {
        var ns = xml.Name.Namespace;
        var data = xml.Element(ns+"Static");
        if (data == null || xml.Elements(ns+"Static").Skip(1).Any()) throw new InvalidDataException("应用须有唯一 Static。");
        var fields = ImmutableArray.CreateBuilder<StaticField>();
        var issues = new HashSet<string>();
        if (app.Definitions.Count == 0 || app.References.Count == 0) issues.Add("缺少静态对象或引用");
        if (xml.Descendants().Any(e => e.Name.LocalName.StartsWith("Module", StringComparison.Ordinal)))
            issues.Add("模块未展开");
        if (xml.Descendants().Any(e => e.Name.LocalName is "ComObject" or "ComObjectRef" &&
            e.Parent?.Parent != data)) issues.Add("存在非静态对象结构");
        var ids = new HashSet<string>();
        foreach (var id in app.Definitions.Keys.Concat(app.References.Keys))
            if (id.StartsWith("M-",StringComparison.Ordinal) && !id.StartsWith(app.Id+"_",StringComparison.Ordinal))
                throw new InvalidDataException($"对象 {id} 不属于应用 {app.Id}。");
        foreach (var node in data.Elements().SelectMany(e => e.Elements()))
        {
            token.ThrowIfCancellationRequested();
            string kind = node.Name.LocalName;
            if (kind is not ("ComObject" or "ComObjectRef" or "Parameter" or "ParameterType")) continue;
            var id = Value(node,"Id");
            if (id == "" || !ids.Add(id)) throw new InvalidDataException("参数或对象标识缺失或冲突。");
            string target = Value(node, kind == "Parameter" ? "ParameterType" : "RefId");
            if (kind is "ComObject" or "ComObjectRef")
            {
                if (kind=="ComObject" && !app.Definitions.ContainsKey(id) ||
                    kind=="ComObjectRef" && !app.References.ContainsKey(id))
                    throw new InvalidDataException($"对象 {id} 位于未支持的容器。");
                foreach (var attr in node.Attributes())
                    if (attr.Name.LocalName is "ReadFlag" or "WriteFlag" or "CommunicationFlag" or
                        "TransmitFlag" or "UpdateFlag" or "ReadOnInitFlag" && attr.Value is not ("Enabled" or "Disabled"))
                        issues.Add("通信标志值需复核");
            }
            if (kind == "ComObjectRef")
            {
                var match = Associations.Lookup(app, id);
                if (match.Conflict != "") throw new InvalidDataException(match.Conflict);
                if (match.Definition == null) throw new InvalidDataException($"引用 {id} 缺少定义 {target}。");
                var def = match.Definition;
                string size = Value(node, "ObjectSize"), dpt = Value(node,"DatapointType");
                if (size != "" && def.Size != "" && Associations.Width(size) != Associations.Width(def.Size))
                    issues.Add("对象位宽覆盖需复核");
                if (dpt != "" && def.Dpt != "" && dpt != def.Dpt) issues.Add("对象 DPT 覆盖需复核");
            }
            if (kind is "ComObject" or "ComObjectRef" && (node.HasElements ||
                node.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name.Namespace != XNamespace.None)))
                issues.Add("对象扩展属性或子内容未解释");
            string details = Attributes(node);
            if (kind == "ParameterType") details += " " + string.Join(" ", node.Descendants()
                .Select(n => n.Name.LocalName + " " + Attributes(n)));
            fields.Add(new(kind,id,target,details));
        }
        var types = fields.Where(f => f.Kind == "ParameterType").Select(f => f.Id).ToHashSet();
        if (fields.Any(f => f.Kind == "Parameter" && !types.Contains(f.Reference))) issues.Add("参数类型缺失");
        if (data.Descendants(ns+"Parameter").Count() != fields.Count(f => f.Kind == "Parameter"))
            issues.Add("嵌套参数未展开");
        limit = string.Join("、", issues);
        // 版本替换还需核对未建模部分。只忽略应用标识及版本，应用号和完整动态子树仍应一致。
        var body = new XElement(xml);
        body.Attribute("Id")?.Remove();
        body.Attribute("ApplicationVersion")?.Remove();
        var program = new ProductProgram("", Signature(body), fields.ToImmutable()) { SourceHash=Signature(xml) };
        return program with { Hash=ProductEvidence.Program(program) };
    }

    internal static ProductPackage Read(string path, CancellationToken token, IProgress<int>? progress = null,
        bool embedded = false, Action<IReadOnlyDictionary<string, XElement>>? inspectApplications = null)
    {
        if (!Path.GetExtension(path).Equals(embedded ? ".knxproj" : ".knxprod",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(embedded ? "请选择来源工程。" : "请选择 .knxprod 产品包。");
        var evidence = new ImportEvidence();
        var roots = new List<XElement>();
        var file = EtsFile.ReadCore(path, token, progress, null, evidence, roots.Add);
        var ns = (XNamespace)file.Schema;
        var companies = roots.SelectMany(r => r.Elements(ns+"ManufacturerData").Elements(ns+"Manufacturer")).ToArray();
        int textBudget = 16_000_000;
        foreach (var node in roots.SelectMany(r => r.DescendantsAndSelf()))
        {
            token.ThrowIfCancellationRequested();
            if (node.Name.LocalName is "EncryptedData" or "Password" ||
                node.Attributes().Any(a => a.Name.LocalName is "Password" or "ProjectPassword" or "PasswordHash" or
                    "EncryptedData" or "PasswordProtected" || a.Name.LocalName == "IsProtected" && a.Value is not ("false" or "0")))
                throw new InvalidDataException("不支持受保护的产品资料。");
            if (node.Name.LocalName.Length > 512 || node.Attributes().Any(a => a.Name.NamespaceName.Length > 512 ||
                a.Name.LocalName.Length > 512 || a.Value.Length > 65536 ||
                (textBudget -= a.Name.NamespaceName.Length + a.Name.LocalName.Length + a.Value.Length) < 0))
                throw new InvalidDataException("扩展属性名称超限。");
        }
        var hardware = companies.Elements(ns+"Hardware").Elements(ns+"Hardware").ToDictionary(x => Value(x,"Id"));
        var products = hardware.Values.Elements(ns+"Products").Elements(ns+"Product").ToDictionary(x => Value(x,"Id"));
        var pairs = hardware.Values.Elements(ns+"Hardware2Programs").Elements(ns+"Hardware2Program").ToDictionary(x => Value(x,"Id"));
        var apps = companies.Elements(ns+"ApplicationPrograms").Elements(ns+"ApplicationProgram").ToDictionary(x => Value(x,"Id"));
        var names = companies.ToLookup(m => Value(m,"RefId"),m => Value(m,"Name"));
        var mappings = new Dictionary<(string Product,string Pair),HashSet<string>>();
        var catalogMakers = new HashSet<string>();
        foreach (var maker in companies)
        foreach (var item in maker.Elements(ns+"Catalog").Descendants(ns+"CatalogItem"))
        {
            string id = Value(item,"ProductRefId"), pair = Value(item,"Hardware2ProgramRefId");
            if (!file.Products.TryGetValue(id,out var product) || product.Manufacturer != Value(maker,"RefId") ||
                file.Assignments.GetValueOrDefault(pair)?.Hardware != product.Hardware)
                throw new InvalidDataException($"目录产品 {id} 与硬件映射 {pair} 不匹配。");
            catalogMakers.Add(product.Manufacturer);
            var category = string.Join(" / ", item.Ancestors(ns+"CatalogSection").Reverse().Select(x => Value(x,"Name")));
            if ((textBudget -= category.Length) < 0) throw new InvalidDataException("目录文本超限。");
            if (!mappings.TryGetValue((id,pair),out var paths)) mappings.Add((id,pair),paths = []);
            if (category != "") paths.Add(category);
        }
        var byHardware = file.Assignments.Values.ToLookup(a => a.Hardware);
        var explicitPairs = mappings.Keys.ToLookup(k => k.Product,k => file.Assignments[k.Pair]);
        var hardwareHashes = hardware.ToDictionary(k => k.Key,k => Hash(Attributes(k.Value)));
        var pairHashes = pairs.ToDictionary(k => k.Key,k => Signature(k.Value));
        var mappingsChecked = new Dictionary<string,MappingEvidence>();
        var programs = new Dictionary<string,ProductProgram>();
        var limits = new Dictionary<string,string>();
        var entries = ImmutableArray.CreateBuilder<ProductEntry>();
        var usedPairs = new HashSet<string>();
        static void Owner(string id, string prefix)
        {
            if (id.StartsWith("M-",StringComparison.Ordinal) && !id.StartsWith(prefix+"_",StringComparison.Ordinal))
                throw new InvalidDataException($"厂家或硬件归属冲突 {id} / {prefix}。");
        }
        foreach (var p in file.Products.Values)
        {
            var h = hardware[p.Hardware];
            var product = products[p.Id];
            Owner(p.Hardware,p.Manufacturer);
            Owner(p.Id,p.Id.Contains("_P-",StringComparison.Ordinal) ? p.Hardware : p.Manufacturer);
            if (p.Version == "") throw new InvalidDataException($"硬件 {p.Hardware} 版本缺失。");
            if (p.Hardware.Contains("_H-",StringComparison.Ordinal))
            {
                int end = p.Hardware.LastIndexOf('-');
                if (!uint.TryParse(p.Hardware[(end+1)..],System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out var encoded) ||
                    !uint.TryParse(p.Version,System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out var declared) || encoded != declared)
                    throw new InvalidDataException($"硬件标识 {p.Hardware} 与版本 {p.Version} 无法核对。");
            }
            var maker = names[p.Manufacturer].Where(s => s != "").Distinct().ToArray();
            if (maker.Length > 1) throw new InvalidDataException("厂家名称声明冲突。");
            int before = entries.Count;
            var productHash = Signature(product);
            var candidates = catalogMakers.Contains(p.Manufacturer) ? explicitPairs[p.Id] : byHardware[p.Hardware];
            foreach (var pair in candidates)
            {
                token.ThrowIfCancellationRequested();
                bool catalog = mappings.TryGetValue((p.Id,pair.Id),out var categories);
                if (!catalog && byHardware[p.Hardware].Count() > 1 && h.Element(ns+"Products")!.Elements(ns+"Product").Skip(1).Any())
                    throw new InvalidDataException("多产品和多映射缺少明确目录，拒绝推断组合。");
                if (entries.Count >= 5000) throw new InvalidDataException("产品映射数量超限。");
                var app = file.Programs.GetValueOrDefault(pair.Application);
                var problem = evidence.Verify(new("",null,"",p.Id,pair.Id,[]),new XElement("Device"),p,pair,app);
                if (problem != "" || app == null) throw new InvalidDataException($"{p.Id} / {pair.Id} {problem}");
                Owner(pair.Id,p.Manufacturer);
                Owner(app.Id,p.Manufacturer);
                if (!programs.ContainsKey(app.Id))
                {
                    programs.Add(app.Id, Inspect(app,apps[app.Id],token,out var limit));
                    limits.Add(app.Id,limit);
                }
                usedPairs.Add(pair.Id);
                ImportEvidence.Version(app.Version,out byte version);
                var key = new ProductKey(p.Manufacturer,p.Hardware,p.Version,p.Id,pair.Id,app.Id,version);
                string hwHash = hardwareHashes[p.Hardware], pairHash = pairHashes[pair.Id];
                string appHash = programs[app.Id].Hash;
                string category = categories?.Count > 0 ? string.Join("、",categories.Order(StringComparer.Ordinal)) : "未提供";
                string model = Value(product,"Model"), series = Value(product,"Series");
                if (!mappingsChecked.TryGetValue(pair.Id,out var mapping))
                    mappingsChecked.Add(pair.Id,mapping=MappingEvidence.From(pairs[pair.Id]));
                var entry = new ProductEntry(key,maker.SingleOrDefault() ?? "未提供",category,series,p.Name,model,p.Model,
                    Value(h,"Name"),app.Name,app.Version,file.Source,file.Digest,file.Schema,
                    hwHash,productHash,pairHash,appHash,"",limits[app.Id]) { Mapping=mapping };
                entries.Add(entry with { Fingerprint=ProductEvidence.Definition(entry) });
            }
            if (entries.Count == before) throw new InvalidDataException($"产品 {p.Id} 缺少明确的硬件应用映射。");
        }
        if (usedPairs.Count != pairs.Count || programs.Count != apps.Count)
            throw new InvalidDataException("存在悬空硬件映射或未关联应用，拒绝拼接。");
        inspectApplications?.Invoke(apps);
        progress?.Report(100);
        return new(file,entries.ToImmutable(),[.. programs.Values]);
    }
}
