using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Knx.Projects;

// 一次预览只产生不可变的 M8 候选和本地核对记录，不持有 XML、口令或诊断索引。
public sealed class EtsImport
{
    public Engineering Candidate { get; }
    public string Report { get; }
    public string Digest { get; }
    public string Origin { get; }
    private readonly string _path;

    private EtsImport(Engineering candidate, string report, string digest, string origin, string path)
        => (Candidate, Report, Digest, Origin, _path) = (candidate, report, digest, origin, path);

    public void CheckSource()
    {
        using var input = File.OpenRead(_path);
        if (input.Length > 32 * 1024 * 1024 || Convert.ToHexString(SHA256.HashData(input)) != Digest)
            throw new InvalidDataException("源文件已变化，请重新预览。");
    }

    public static EtsImport Preview(string file, CancellationToken token = default, IProgress<int>? progress = null)
    {
        string path = Path.GetFullPath(file);
        if (!path.EndsWith(".knxproj", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("仅支持 .knxproj 工程。");
        XElement? site = null;
        string guid = "", installationVersion = "", installationCreator = "";
        void Inspect(XElement root, bool header)
        {
            XNamespace ns = root.Name.Namespace;
            if (root.DescendantsAndSelf().Attributes().Any(a => a.Value.Length > 0 &&
                a.Name.LocalName is "Password" or "ProjectPassword" or "PasswordHash" or "EncryptedData" or "PasswordProtected" ||
                a.Name.LocalName == "IsProtected" && a.Value is not ("false" or "0")) ||
                root.Descendants().Any(e => e.Name.LocalName is "EncryptedData" or "ProjectPassword"))
                throw new InvalidDataException("不支持受保护工程，请提供获授权的未加密导出。");
            if (root.Descendants().Any(e => e.Name.LocalName is "Locations" or "Space" or "DeviceInstanceRef" &&
                !e.Ancestors(ns + "Installation").Any()))
                throw new InvalidDataException("位置数据不在安装节点内。");
            if (header)
            {
                string? raw = (string?)root.Descendants(ns + "ProjectInformation").FirstOrDefault()?.Attribute("Guid");
                if (raw != null)
                    guid = Guid.TryParse(raw, out var id) && id != Guid.Empty ? id.ToString("N") :
                        throw new InvalidDataException("工程 Guid 无效。");
            }
            else
            {
                site = root.Descendants(ns + "Installation").FirstOrDefault();
                installationVersion = Field(root, "ToolVersion");
                installationCreator = Field(root, "CreatedBy");
            }
        }
        var source = EtsFile.ReadCore(path, token, progress, Inspect);
        if (site == null || source.Name == "") throw new InvalidDataException("缺少安装或工程名称。");
        if (source.Creator != "ETS5" || !Version.TryParse(source.ToolVersion, out var version) ||
            version.Major != 5 || version.Minor != 7 ||
            installationVersion != "" && installationVersion != source.ToolVersion ||
            installationCreator != "" && installationCreator != source.Creator)
            throw new InvalidDataException("工具版本缺失、冲突或未支持。仅接受 ETS5 5.7 系列、Schema 20。");
        progress?.Report(88);
        var origin = guid == "" ? "目录-" + source.ProjectId : "Guid-" + guid;
        var builder = new Converter(source, site, token);
        var data = builder.ConvertProject(origin);
        progress?.Report(98);
        token.ThrowIfCancellationRequested();
        var report = builder.Summary(data, origin);
        progress?.Report(100);
        return new(data, report, source.Digest, origin, path);
    }

    private static string Field(XElement e, string name)
    {
        var value = (string?)e.Attribute(name) ?? "";
        if (value.Length > 512 || value.Any(char.IsControl)) throw new InvalidDataException($"无效的 {name}。");
        return value.Trim();
    }

    private sealed class Converter(EtsFile file, XElement site, CancellationToken token)
    {
        private readonly XNamespace ns = site.Name.Namespace;
        private readonly List<Node> nodes = [];
        private readonly List<SourceLink> links = [];
        private readonly Dictionary<string, Node> targets = [];
        private readonly StringBuilder details = new(), issues = new();
        private readonly HashSet<string> incompatible = [];
        private readonly Dictionary<(string,string),string> instanceWidths = [];
        private int warnings, omitted, convertedObjects, generated;
        private static string Id(XElement e) => Field(e, "Id");
        private static int Number(XElement e, string key = "Address") =>
            int.TryParse(Field(e, key), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? n : throw new InvalidDataException($"{Id(e)} 缺少合法 {key}。");

        private void Append(StringBuilder buffer, string line)
        {
            token.ThrowIfCancellationRequested();
            if (details.Length + issues.Length + line.Length > 4_000_000)
                throw new InvalidDataException("转换明细超过 400 万字符，未提交。");
            buffer.AppendLine(line);
        }

        private void Warn(string reason)
        {
            warnings++;
            Append(issues, reason);
        }

        private void Skip(string reason)
        {
            omitted++;
            Warn("未转换 · " + reason);
        }

        private Node Add(Kind kind, string id, string name, Guid parent = default, int number = 0,
            Guid location = default, string model = "", string dpt = "")
        {
            var key = Guid.NewGuid();
            if (name == "")
            {
                name = $"[未命名{kind}]";
                Warn($"{kind} {id} 缺少名称，使用占位显示 {name}。");
            }
            var n = new Node(key, kind, name, parent, number, location, model, dpt);
            nodes.Add(n);
            if (id != "" && !targets.TryAdd(id, n)) throw new InvalidDataException($"重复来源标识 {id}。");
            string suffix = (parent == Guid.Empty ? "" : $" 上级 {parent}") +
                (Node.Limit(kind) == 0 ? "" : $" 编号 {number}") +
                (location == Guid.Empty ? "" : $" 位置 {location}") +
                (model == "" ? "" : $" 产品 {model}") + (dpt == "" ? "" : $" DPT {dpt}");
            Append(details, $"{kind} {id} → {key} {name}{suffix}");
            return n;
        }

        public Engineering ConvertProject(string origin)
        {
            if (file.ToolVersion != "5.7.1428.39779")
                Warn("该 5.7 构建未获公开实样验证，仅转换符合已知结构的字段。");
            if (origin.StartsWith("目录-",StringComparison.Ordinal))
                Warn("源工程无 Guid，目录标识只能提示疑似修订。");
            var ids = new HashSet<string>();
            foreach (var e in site.Descendants())
            {
                token.ThrowIfCancellationRequested();
                string tag = e.Name.LocalName;
                if (tag == "Locations" && (e.Parent != site || site.Elements(ns+"Locations").Skip(1).Any()))
                    throw new InvalidDataException("位置容器重复或层次错误。");
                if (tag is "Area" or "Line" or "Space" or "GroupRange" or "GroupAddress" or "DeviceInstance")
                {
                    if (Id(e) != "" && !ids.Add(Id(e))) throw new InvalidDataException($"来源标识冲突 {Id(e)}。");
                    if (Id(e) == "") Warn($"{tag} {Field(e,"Name")} 未提供标识，按结构位置核对，不用于跨工程匹配。");
                }
                else if (tag is not ("Locations" or "Topology" or "GroupAddresses" or "GroupRanges" or
                    "ComObjectInstanceRefs" or "ComObjectInstanceRef" or "DeviceInstanceRef" or "UnassignedDevices"))
                    Warn($"未支持元素 {tag} {Id(e)}，仅保留在原件。");
            }
            foreach (var warning in file.Warnings) Warn(warning);
            if (site.Element(ns + "Topology") == null) Warn("无拓扑。");
            if (site.Element(ns + "Locations") == null) Warn("无建筑位置。");
            if (file.Groups.Length == 0) Warn("无组地址。");
            if (file.Devices.Where(d => d.Address != null).GroupBy(d => d.Address).Any(g => g.Count() > 1))
                throw new InvalidDataException("来源物理地址重复。");
            LocationsAndDevices();
            Groups();
            Objects();
            if (generated != 0) Warn($"按地址数值生成 {generated} 个三级显示节点，未使用虚构的来源标识。");
            if (origin.Length > 380) throw new InvalidDataException("工程来源标识过长。");
            var data = Engineering.New(file.Name) with
            {
                Notes = $"ETS5 {file.ToolVersion} /20 {origin} {file.Digest}",
                Nodes = [.. nodes], Links = [.. links]
            };
            _ = new CheckedProject(data);
            return data;
        }

        public string Summary(Engineering data, string origin)
        {
            int Count(params Kind[] kinds) => nodes.Count(n => kinds.Contains(n.Kind));
            int Total(string tag) => site.Descendants(ns + tag).Count();
            int objects = file.Devices.Sum(d => d.Objects.Length);
            int edges = file.Devices.Sum(d => d.Objects.Sum(o => o.Links.Length));
            return $"""
                ETS 工程导入预览 · 部分支持 · 仅新建独立工程
                {file.Source}  {file.Name}  {file.ProjectId}  {origin}  安装 {file.Installation}
                {file.Creator} {file.ToolVersion}  {file.Schema}  {file.Style}
                SHA-256 {file.Digest}
                目标 {data.Id}  新增 {nodes.Count} 个节点（含派生 {generated}）  修改和覆盖 0
                已转换 / 来源
                建筑及空间 {Count(Kind.建筑,Kind.楼层,Kind.房间,Kind.空间)}/{Total("Space")}   区域 {Count(Kind.区域)}/{Total("Area")}   线路 {Count(Kind.线路)}/{Total("Line")}
                设备 {Count(Kind.设备)}/{file.Devices.Length}   组地址 {Count(Kind.组地址)}/{file.Groups.Length}   原组层级 {Count(Kind.主组,Kind.中组)-generated}/{Total("GroupRange")}
                静态对象 {convertedObjects}/{objects}   关联 {links.Count}/{edges}
                未转换 {omitted} 项（含对象、关联及结构）   异常与提示共 {warnings} 项
                不导入参数、程序、附件、安全配置、介质设置及其他未列字段。来源名称去除首尾空白。
                保留原件。确认后将本记录保存至新工程旁的 .import.txt，仅供本地核对。
                ── 差异与可能损失 ──
                {issues}
                ── 来源 → 本地身份及引用 ──
                {details}
                """;
        }

        private void LocationsAndDevices()
        {
            var locations = new Dictionary<string, Guid>();
            var devices = file.Devices.ToDictionary(d => d.Id);
            foreach (var s in site.Descendants(ns + "Space"))
            {
                string type = Field(s, "Type");
                Kind? kind = type switch
                {
                    "Building" => Kind.建筑, "Floor" => Kind.楼层, "Room" => Kind.房间,
                    "Space" or "RoomPart" => Kind.空间, _ => null
                };
                var parent = s.Parent!;
                var mapped = parent.Name == ns + "Space" ? targets.GetValueOrDefault(Id(parent)) : null;
                bool valid = kind == Kind.建筑 ? parent.Name == ns + "Locations" && parent.Parent == site :
                    kind.HasValue && mapped != null && mapped.Kind == Node.ParentKind(kind.Value);
                if (!valid || Id(s) == "")
                {
                    Skip($"空间 {Id(s)} {type} {Field(s,"Name")} 标识、类型或上级无法对应。");
                    continue;
                }
                Add(kind!.Value, Id(s), Field(s,"Name"), mapped?.Id ?? default);
            }
            foreach (var r in site.Descendants(ns + "DeviceInstanceRef"))
            {
                string id = Field(r,"RefId");
                if (id.StartsWith("DI-",StringComparison.Ordinal)) id = file.Installation + "_" + id;
                if (!devices.ContainsKey(id) || r.Parent?.Name != ns + "Space" ||
                    targets.GetValueOrDefault(Id(r.Parent)) is not { Kind: Kind.房间 or Kind.空间 } room)
                    Skip($"设备位置 {id} → {Id(r.Parent!)} 悬空或级别不支持。");
                else if (!locations.TryAdd(id, room.Id))
                    throw new InvalidDataException($"设备 {id} 有重复或冲突位置。");
            }
            foreach (var area in site.Elements(ns + "Topology").Elements(ns + "Area"))
            {
                var a = Add(Kind.区域, Id(area), Field(area,"Name"), number:Number(area));
                foreach (var line in area.Elements(ns + "Line"))
                {
                    var l = Add(Kind.线路, Id(line), Field(line,"Name"), a.Id, Number(line));
                    Append(details, $"线路 {l.Id} 介质 {Field(line,"MediumTypeRefId")}（仅记录）");
                    foreach (var xml in line.Elements(ns + "DeviceInstance"))
                    {
                        var d = devices[Id(xml)];
                        var type = Field(xml, "Type");
                        var address = d.Address;
                        if (address == null || (address & 255) == 0 || type is not ("" or "Device") ||
                            Field(xml,"IsCoupler") is "true" or "1" || Field(xml,"IsInterface") is "true" or "1")
                        {
                            Skip($"设备 {d.Id} {d.Name} {d.ProductId} {type} {address} 缺少地址或耦合器、接口、特殊类型。");
                            continue;
                        }
                        if (Number(xml) != (address.Value & 255) || (address >> 8) != (a.Number << 4 | l.Number))
                            throw new InvalidDataException($"设备 {d.Id} 线路归属冲突。");
                        Add(Kind.设备, d.Id, d.Name, l.Id, Number(xml), locations.GetValueOrDefault(d.Id), d.ProductId);
                        var product = file.Products.GetValueOrDefault(d.ProductId);
                        var pair = file.Assignments.GetValueOrDefault(d.AssignmentId);
                        var app = file.Programs.GetValueOrDefault(pair?.Application ?? "");
                        if (product == null || pair?.Hardware != product.Hardware || app?.Manufacturer != product.Manufacturer ||
                            string.IsNullOrEmpty(app?.Version))
                            Warn($"{d.Id} 产品或应用版本不完整，型号栏仅保留来源引用。");
                        string version = Field(xml,"ApplicationVersion");
                        string appId = Field(xml,"ApplicationProgramRefId");
                        if (version != "" && version != app?.Version || appId != "" && appId != app?.Id)
                        {
                            incompatible.Add(d.Id);
                            Warn($"{d.Id} 来源应用 {appId} 版本 {version} 不匹配。");
                        }
                        foreach (var (instance,element) in d.Objects.Zip(xml.Elements(ns+"ComObjectInstanceRefs").Elements(ns+"ComObjectInstanceRef")))
                            instanceWidths.Add((d.Id,instance.Id),Field(element,"ObjectSize"));
                        Append(details, $"{d.Id} {a.Number}.{l.Number}.{Number(xml)} 厂家 {product?.Manufacturer} 型号 {product?.Model} 硬件版 {product?.Version} 硬件关联 {d.AssignmentId} 应用 {pair?.Application} 版本 {app?.Version}");
                    }
                }
            }
            foreach (var d in site.Descendants(ns + "UnassignedDevices").Elements(ns + "DeviceInstance"))
                Skip($"未分配设备 {Id(d)} {Field(d,"Name")} {Field(d,"ProductRefId")} 无线路。");
        }

        private void Groups()
        {
            var main = new Dictionary<int,Node>();
            var middle = new Dictionary<int,Node>();
            var mapped = new Dictionary<XElement,Node>();
            if (file.Style != "ThreeLevel")
                Warn($"{file.Style} 按相同 16 位数值转三级，原显示及分组仅在报告中保留。");
            foreach (var range in site.Descendants(ns + "GroupRange"))
            {
                var name = Field(range, "Name");
                if (range.Attribute("RangeStart") != null && Number(range,"RangeStart") > 65535 ||
                    range.Attribute("RangeEnd") != null && Number(range,"RangeEnd") > 65535 ||
                    range.Attribute("RangeStart") != null && range.Attribute("RangeEnd") != null &&
                    Number(range,"RangeStart") > Number(range,"RangeEnd"))
                    throw new InvalidDataException($"组范围 {Id(range)} 越界或倒置。");
                int depth = range.Ancestors(ns + "GroupRange").Count();
                if (file.Style != "ThreeLevel" || depth > 1 || range.Attribute("RangeStart") == null || range.Attribute("RangeEnd") == null)
                {
                    Skip($"组层级 {Id(range)} {name} {Field(range,"RangeStart")}～{Field(range,"RangeEnd")} 非标准三级范围，按数值派生。");
                    continue;
                }
                int start = Number(range, "RangeStart"), end = Number(range, "RangeEnd");
                int width = depth == 0 ? 2048 : 256;
                if (start > 65535 || start % width != 0 || end != start + width - 1)
                    throw new InvalidDataException($"层级 {Id(range)} 地址范围异常。");
                var parent = mapped.GetValueOrDefault(range.Parent!);
                if (depth == 1 && parent?.Number != start >> 11)
                    throw new InvalidDataException($"中组 {Id(range)} 缺失或冲突上级。");
                var n = depth == 0 ? Add(Kind.主组,Id(range),name,number:start >> 11) :
                    Add(Kind.中组,Id(range),name,parent!.Id,start >> 8 & 7);
                if (!(depth == 0 ? main : middle).TryAdd(start >> (depth == 0 ? 11 : 8), n))
                    throw new InvalidDataException($"组范围 {Id(range)} 重复。");
                mapped.Add(range,n);
            }
            var groups = file.Groups.ToDictionary(g => g.Id);
            foreach (var xml in site.Descendants(ns + "GroupAddress"))
            {
                var g = groups[Id(xml)];
                int hi = g.Address >> 11, mid = g.Address >> 8;
                foreach (var r in xml.Ancestors(ns + "GroupRange"))
                    if (r.Attribute("RangeStart") != null && Number(r,"RangeStart") > g.Address ||
                        r.Attribute("RangeEnd") != null && Number(r,"RangeEnd") < g.Address)
                        throw new InvalidDataException($"{g.Id} 数值与来源层级冲突。");
                if (!main.TryGetValue(hi,out var a))
                {
                    generated++;
                    main.Add(hi, a = Add(Kind.主组,"",$"[派生主组 {hi}]", number:hi));
                }
                if (!middle.TryGetValue(mid,out var b))
                {
                    generated++;
                    middle.Add(mid, b = Add(Kind.中组,"",$"[派生中组 {mid & 7}]",a.Id,mid & 7));
                }
                string type = Associations.Normalize(g.Dpt);
                if (!System.Text.RegularExpressions.Regex.IsMatch(type, @"^[1-9][0-9]{0,4}\.[0-9]{3}$"))
                {
                    Warn($"{g.Id} DPT 缺失、冲突或不支持 {g.Dpt}，留空。");
                    type = "";
                }
                Add(Kind.组地址,g.Id,g.Name,b.Id,g.Address & 255,dpt:type);
                Append(details, $"{g.Id} {g.Hierarchy} {g.Display(file.Style)} = {g.Address} → {g.Display("ThreeLevel")} 来源 DPT {g.Dpt}");
            }
        }

        private void Objects()
        {
            var warnings = new List<string>();
            var bindings = Associations.Resolve(file,null,warnings,token);
            foreach (var warning in warnings) Warn(warning);
            foreach (var b in bindings)
            {
                var obj = b.Instance;
                var device = targets.GetValueOrDefault(b.DeviceId);
                var app = file.Programs.GetValueOrDefault(b.Application);
                var def = app?.Definitions.GetValueOrDefault(b.DefinitionId);
                var reference = app?.References.GetValueOrDefault(obj.Reference) ??
                    app?.References.GetValueOrDefault(b.Application + "_" + obj.Reference);
                string label = $"{b.DeviceId}/{obj.Id}";
                string type = Associations.Normalize(b.Dpt);
                int bits = type switch { "1.001" => 1, "5.001" or "5.010" => 8, _ => 0 };
                Append(details, $"对象 {label} 引用 {obj.Reference} 应用 {b.Application} v{app?.Version} 定义 {b.DefinitionId} DPT {obj.Dpt}/{reference?.Dpt}/{def?.Dpt} 位宽 {reference?.Size}/{def?.Size}");
                string instanceSize = instanceWidths.GetValueOrDefault((b.DeviceId,obj.Id)) ?? "";
                if (instanceSize != "") Append(details, $"实例 {label} 位宽 {instanceSize}");
                string reason = incompatible.Contains(b.DeviceId) ? "应用版本不匹配" : device == null ? "设备未转换" :
                    !b.Complete || def == null || reference == null || string.IsNullOrEmpty(app?.Version) ? "定义、引用或应用版本缺失" :
                    obj.Links.Length != b.GroupIds.Length ? "重复或悬空引用" :
                    bits == 0 ? "缺失或超出静态 DPT 范围" :
                    new[] {obj.Dpt,reference.Dpt,def.Dpt}.Any(s => s != "" && Associations.Normalize(s) != type) ? "DPT 冲突" :
                    instanceSize != "" && Associations.Width(instanceSize) != bits || Associations.Width(b.Size) != bits || def.Size != "" && Associations.Width(def.Size) != bits ? "位宽冲突" : "";
                int count = links.Count;
                foreach (string raw in obj.Links)
                {
                    string key = raw.StartsWith("GA-", StringComparison.Ordinal) ? file.Installation + "_" + raw : raw;
                    var group = targets.GetValueOrDefault(key);
                    if (reason != "" || group?.Kind != Kind.组地址 || group.Dpt != type)
                    {
                        Skip($"{label} → {raw} " + (reason == "" ? "组 DPT 缺失或冲突" : reason));
                        continue;
                    }
                    links.Add(new(device!.Id,group.Id,file.Digest,"",b.DeviceId,key,device.Model,obj.Id,
                        obj.Reference,b.Application,app!.Version,b.DefinitionId,type,bits));
                    Append(details, $"关联 {label} → {key} 对应 {device.Id}/{obj.Id} → {group.Id} {type} {bits} bit");
                }
                if (links.Count == count) Skip($"对象 {label} 无可验证关联，M8 不保存独立对象。");
                else convertedObjects++;
            }
        }
    }
}
