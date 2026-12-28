using System.Collections.Immutable;
using System.Globalization;
using System.Xml.Linq;

namespace Knx.Projects;

public sealed record Product(string Manufacturer, string Hardware, string Id, string Name, string Model, string Version);
public sealed record Assignment(string Hardware, string Id, string Application);
public sealed record Definition(string Id, string Name, string Number, string Size, string Dpt)
{
    internal ObjectAttributes Attributes { get; init; } = ObjectAttributes.Empty;
}
public sealed record ObjectRef(string Id, string Base, string Text, string Size, string Dpt)
{
    internal ObjectAttributes Attributes { get; init; } = ObjectAttributes.Empty;
}
public sealed record EtsProgram(string Manufacturer, string Id, string Name, string Version,
    ImmutableDictionary<string, Definition> Definitions, ImmutableDictionary<string, ObjectRef> References);
public sealed record Instance(string Id, string Reference, string Text, string Dpt, ImmutableArray<string> Links);
public sealed record Device(string Id, ushort? Address, string Name, string ProductId, string AssignmentId,
    ImmutableArray<Instance> Objects);
public sealed record Group(string Id, ushort Address, string Name, string Hierarchy, string Dpt)
{
    public string Display(string style) => style switch
    {
        "ThreeLevel" => $"{Address >> 11}/{Address >> 8 & 7}/{Address & 255}",
        "TwoLevel" => $"{Address >> 11}/{Address & 2047}",
        _ => Address.ToString(CultureInfo.InvariantCulture)
    };
}

public sealed record EtsFile(string Source, string Digest, string Schema, string Creator, string ToolVersion,
    string ProjectId, string Name, string Style, string Installation, ImmutableArray<Device> Devices,
    ImmutableArray<Group> Groups, ImmutableDictionary<string, Product> Products,
    ImmutableDictionary<string, Assignment> Assignments, ImmutableDictionary<string, EtsProgram> Programs,
    ImmutableArray<string> Warnings)
{
    public bool IsProject => ProjectId != "";
    private static string Field(XElement? e, string field, bool required = false)
    {
        string value = ((string?)e?.Attribute(field) ?? "").Trim();
        if (required && value == "" || value.Length > 512 || value.Any(char.IsControl))
            throw new InvalidDataException($"缺少或无效的 {field} 字段。");
        return value;
    }
    private static string Id(XElement e) => Field(e, "Id", true);
    private static int Address(XElement e, int max) =>
        int.TryParse(Field(e, "Address"), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= max
            ? n : throw new InvalidDataException("地址不是有效的 KNX 数值。");

    // 只约束实际建模的路径。可选分支允许完全缺失，但不能藏在未读取的容器中。
    private static void ValidateLayout(XElement root, bool header)
    {
        XNamespace ns = root.Name.Namespace;
        foreach (var node in root.Descendants())
        {
            string? parent = node.Parent?.Name.LocalName;
            bool valid = node.Name.LocalName switch
            {
                "Project" => node.Parent == root,
                "ProjectInformation" => header && parent == "Project",
                "Installations" => !header && parent == "Project",
                "Installation" => parent == "Installations",
                "Topology" or "GroupAddresses" => parent == "Installation",
                "Area" => parent == "Topology",
                "Line" => parent == "Area",
                "UnassignedDevices" => parent == "Topology",
                "DeviceInstance" => parent is "Line" or "UnassignedDevices" &&
                    node.Ancestors(ns + "Topology").Any(),
                "ComObjectInstanceRefs" => parent == "DeviceInstance",
                "ComObjectInstanceRef" => parent == "ComObjectInstanceRefs",
                "GroupRanges" => parent == "GroupAddresses",
                "GroupRange" => parent is "GroupRanges" or "GroupRange",
                "GroupAddress" => parent == "GroupRange",
                _ => true
            };
            if (!valid) throw new InvalidDataException($"工程层次不支持，{node.Name.LocalName} 所在位置错误。");
        }
        foreach (string name in new[] { "Project", "ProjectInformation", "Installations", "Installation",
            "Topology", "GroupAddresses", "GroupRanges" })
            if (root.Descendants(ns + name).Skip(1).Any())
                throw new InvalidDataException($"工程节点 {name} 必须唯一。");
    }

    private static string LocalReference(string reference)
    {
        int start = reference.IndexOf("_O-", StringComparison.Ordinal);
        return start < 0 ? reference : reference[(start + 1)..];
    }

    public static EtsFile Read(string path, CancellationToken token = default, IProgress<int>? progress = null)
        => ReadCore(path, token, progress, null);

    // 只在导入时观察同一份已通过归档和结构校验的 XML，不向只读索引附加可变数据。
    internal static EtsFile ReadCore(string path, CancellationToken token, IProgress<int>? progress,
        Action<XElement, bool>? inspect, ImportEvidence? evidence = null, Action<XElement>? inspectProduct = null)
    {
        bool project = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".knxproj" => true, ".knxprod" => false, _ => throw new InvalidDataException("不支持的文件扩展名。")
        };
        var products = new Dictionary<string, Product>();
        var programs = new Dictionary<string, EtsProgram>();
        var assignments = new Dictionary<string, Assignment>();
        var devices = new List<Device>();
        var groups = new List<Group>();
        var warnings = new List<string>();
        string schema = "", creator = "", version = "", projectId = "", title = "", style = "", installation = "";
        bool header = false;
        int edges = 0, hierarchyBudget = 4_000_000;
        var ids = new HashSet<string>();
        string Unique(XElement e)
        {
            var id = Id(e);
            if (!ids.Add(id)) throw new InvalidDataException("标识冲突，无法唯一引用。");
            return id;
        }

        void Accept(string pathInZip, XElement root)
        {
            XNamespace ns = root.Name.Namespace;
            string uri = ns.NamespaceName;
            if (root.Name != ns + "KNX" || (uri != "http://knx.org/xml/project/20" &&
                (project || uri != "http://knx.org/xml/project/11")) || schema != "" && schema != uri)
                throw new InvalidDataException("不支持的 KNX 格式、混合命名空间或版本。");
            schema = uri;
            if (root.Descendants().Any(e => e.Name.Namespace != ns))
                throw new InvalidDataException("数据子节点命名空间不一致。");
            var parts = pathInZip.Split('/');
            if (parts[0].StartsWith("P-", StringComparison.Ordinal))
            {
                ValidateLayout(root, parts[1] == "project.xml");
                inspect?.Invoke(root, parts[1] == "project.xml");
                var p = root.Element(ns + "Project");
                if (!project || p == null || root.Elements(ns + "Project").Count() != 1 ||
                    Id(p) != parts[0] || projectId != "" && projectId != Id(p))
                    throw new InvalidDataException("项目标识不一致或含多个工程。");
                projectId = Id(p);
                if (parts[1] == "project.xml")
                {
                    var info = p.Element(ns + "ProjectInformation");
                    if (header || info == null) throw new InvalidDataException("工程信息缺失或重复。");
                    if (Field(info, "ProjectPassword") != "" || Field(info, "Password") != "")
                        throw new InvalidDataException("不支持密码保护工程。");
                    header = true;
                    creator = Field(root, "CreatedBy");
                    version = Field(root, "ToolVersion");
                    title = Field(info, "Name");
                    style = Field(info, "GroupAddressStyle", true);
                    if (style is not ("ThreeLevel" or "TwoLevel" or "Free"))
                        throw new InvalidDataException("不支持的组地址表示方式。");
                    return;
                }
                var sites = p.Elements(ns + "Installations").Elements(ns + "Installation").ToArray();
                string number = Path.GetFileNameWithoutExtension(parts[1]);
                if (installation != "" || sites.Length != 1 || !ushort.TryParse(number, out _))
                    throw new InvalidDataException("缺少安装数据或不支持多个安装。");
                installation = projectId + "-" + number;
                var site = sites[0];
                foreach (var g in site.Elements(ns + "GroupAddresses").Descendants(ns + "GroupAddress"))
                {
                    token.ThrowIfCancellationRequested();
                    string levels = string.Join(" / ", g.Ancestors(ns + "GroupRange").Reverse().Select(x => Field(x, "Name")));
                    if ((hierarchyBudget -= levels.Length) < 0) throw new InvalidDataException("组地址层级文本超限。");
                    groups.Add(new(Unique(g), (ushort)Address(g, 65535), Field(g, "Name"), levels, Field(g, "DatapointType")));
                }
                foreach (var d in site.Elements(ns + "Topology").Descendants(ns + "DeviceInstance"))
                {
                    token.ThrowIfCancellationRequested();
                    ushort? address = null;
                    if (d.Parent is { } line && line.Name == ns + "Line" && line.Parent is { } area &&
                        area.Name == ns + "Area" && d.Attribute("Address") != null)
                        address = (ushort)(Address(area, 15) << 12 | Address(line, 15) << 8 | Address(d, 255));
                    if (address == null) warnings.Add($"设备 {Id(d)} 没有可用物理地址。");
                    var objects = new List<Instance>();
                    var seen = new HashSet<string>();
                    var explicitIds = new Dictionary<string, bool>();
                    foreach (var o in d.Elements(ns + "ComObjectInstanceRefs").Elements(ns + "ComObjectInstanceRef"))
                    {
                        var reference = Field(o, "RefId", true);
                        string rawLinks = (string?)o.Attribute("Links") ?? "";
                        if (rawLinks.Length > 65536) throw new InvalidDataException("单对象关联超限。");
                        var links = rawLinks.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if ((edges += links.Length) > 100000 || links.Any(x => x.Length > 512))
                            throw new InvalidDataException("对象关联超限。");
                        var id = Field(o, "Id");
                        // 同设备长短引用只有在各自拥有不同的显式实例 ID 时才可并存。
                        string local = LocalReference(reference);
                        if (explicitIds.TryGetValue(local, out bool prior) && (!prior || id == ""))
                            throw new InvalidDataException("设备对象引用别名重复，缺少独立实例 ID。");
                        explicitIds[local] = id != "";
                        if (id == "") id = local;
                        if (!seen.Add(id)) throw new InvalidDataException("设备对象身份冲突。");
                        objects.Add(new(id, reference, Field(o, "Text"), Field(o, "DatapointType"), [.. links]));
                    }
                    devices.Add(new(Unique(d), address, Field(d, "Name"), Field(d, "ProductRefId"),
                        Field(d, "Hardware2ProgramRefId"), [.. objects]));
                }
                if (site.Descendants(ns + "ModuleInstance").Any()) warnings.Add("模块实例未展开。");
                return;
            }

            inspectProduct?.Invoke(root);
            if (!project) { creator = Field(root, "CreatedBy"); version = Field(root, "ToolVersion"); }
            foreach (var m in root.Elements(ns + "ManufacturerData").Elements(ns + "Manufacturer"))
            {
                string manufacturer = Field(m, "RefId", true);
                if (manufacturer != parts[0]) throw new InvalidDataException("厂家目录与引用不一致。");
                foreach (var hw in m.Elements(ns + "Hardware").Elements(ns + "Hardware"))
                {
                    var key = Unique(hw);
                    foreach (var item in hw.Elements(ns + "Products").Elements(ns + "Product"))
                        products.Add(Unique(item), new(manufacturer, key, Id(item), Field(item, "Text"),
                            Field(item, "OrderNumber"), Field(hw, "VersionNumber")));
                    foreach (var pair in hw.Elements(ns + "Hardware2Programs").Elements(ns + "Hardware2Program"))
                    {
                        var refs = pair.Elements(ns + "ApplicationProgramRef").ToArray();
                        if (refs.Length != 1) warnings.Add("硬件关联缺失或包含多个应用。");
                        evidence?.Observe(Id(pair), pair);
                        assignments.Add(Unique(pair), new(key, Id(pair), refs.Length == 1 ? Field(refs[0], "RefId") : ""));
                    }
                }
                foreach (var a in m.Elements(ns + "ApplicationPrograms").Elements(ns + "ApplicationProgram"))
                {
                    token.ThrowIfCancellationRequested();
                    var data = a.Elements(ns + "Static");
                    var defs = data.Elements(ns + "ComObjectTable").Elements(ns + "ComObject")
                        .ToImmutableDictionary(Unique, o => new Definition(Id(o), Field(o, "Text"), Field(o, "Number"),
                            Field(o, "ObjectSize"), Field(o, "DatapointType")) { Attributes = new(o) });
                    var refs = data.Elements(ns + "ComObjectRefs").Elements(ns + "ComObjectRef")
                        .ToImmutableDictionary(Unique, o => new ObjectRef(Id(o), Field(o, "RefId", true), Field(o, "Text"),
                            Field(o, "ObjectSize"), Field(o, "DatapointType")) { Attributes = new(o) });
                    if (refs.Values.Any(r => !defs.ContainsKey(r.Base))) warnings.Add("产品对象引用缺少定义。");
                    if (defs.Count == 0) warnings.Add("未找到支持的静态通信对象。");
                    evidence?.Observe(Id(a), a);
                    programs.Add(Unique(a), new(manufacturer, Id(a), Field(a, "Name"), Field(a, "ApplicationVersion"), defs, refs));
                }
            }
        }
        var digest = ArchiveReader.Read(path, Accept, token, progress);
        if (project && (!header || installation == "") || !project && (products.Count == 0 || programs.Count == 0))
            throw new InvalidDataException("缺少工程、安装或产品定义，文件不完整或结构不支持。");
        if (assignments.Values.Any(x => !programs.ContainsKey(x.Application))) warnings.Add("应用程序引用缺失。");
        if (products.Count > 0 && assignments.Count == 0) warnings.Add("缺少硬件与应用关联。");
        return new(Path.GetFileName(path), digest, schema, creator, version, projectId, title, style, installation,
            [.. devices], [.. groups], products.ToImmutableDictionary(), assignments.ToImmutableDictionary(),
            programs.ToImmutableDictionary(), [.. warnings]);
    }
}
