using System.Collections.Immutable;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace Knx.Projects;

public enum Kind { 建筑, 楼层, 房间, 空间, 区域, 线路, 设备, 主组, 中组, 组地址 }

// Number 只存本级编号。改上级或移动时无法遗留旧前缀。
public sealed record Node(Guid Id, Kind Kind, string Name,
    [property: JsonRequired] Guid Parent = default, [property: JsonRequired] int Number = 0,
    [property: JsonRequired] Guid Location = default, [property: JsonRequired] string Model = "",
    [property: JsonRequired] string Dpt = "")
{
    // with 保留内存来源。令牌只用于判定编辑来源，不参与文件格式、值比较或持久身份。
    private object? Origin { get; init; }
    [JsonIgnore] public bool IsBound => Origin != null;
    public Node BindCopy() => this with { Origin = new object() };
    public bool IsEditOf(Node current) => Id == current.Id && IsBound && ReferenceEquals(Origin, current.Origin);

    private (Guid, Kind, string, Guid, int, Guid, string, string) Values =>
        (Id, Kind, Name, Parent, Number, Location, Model, Dpt);
    public bool Equals(Node? other) => other != null && Values.Equals(other.Values);
    public override int GetHashCode() => Values.GetHashCode();

    public static Kind? ParentKind(Kind kind) => kind switch
    {
        Kind.楼层 => Kind.建筑, Kind.房间 => Kind.楼层, Kind.空间 => Kind.房间,
        Kind.线路 => Kind.区域, Kind.设备 => Kind.线路,
        Kind.中组 => Kind.主组, Kind.组地址 => Kind.中组, _ => null
    };
    public static int Limit(Kind kind) => kind switch
    {
        Kind.区域 or Kind.线路 => 15, Kind.主组 => 31, Kind.中组 => 7,
        Kind.设备 or Kind.组地址 => 255, _ => 0
    };
}

// 仅保留经核对的静态关联和来源证据，不持有 ETS 包、产品库或诊断索引。
public sealed record SourceLink(Guid Device, Guid Group, string Digest, string Catalog, string SourceDevice,
    string SourceGroup, string ProductId, string InstanceId, string Object, string Application, string Version, string Definition, string Type, int Bits);

public sealed record Engineering(Guid Id, long Revision, string Name, string Notes,
    ImmutableArray<Node> Nodes, ImmutableArray<SourceLink> Links)
{
    // 缺省时 v2 JSON 和本机来源凭据摘要均保持逐字节兼容。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeviceConfigurations? Configurations { get; init; }
    [JsonIgnore] public ImmutableArray<DeviceConfiguration> Devices => Configurations?.Items ?? [];
    public DeviceConfiguration? Configuration(Guid device) => Devices.SingleOrDefault(c=>c.Device==device);
    public bool SameContent(Engineering other) => Name==other.Name && Notes==other.Notes &&
        Nodes.SequenceEqual(other.Nodes) && Links.SequenceEqual(other.Links) &&
        (Configurations==other.Configurations || ProductPackage.Hash(Configurations)==ProductPackage.Hash(other.Configurations));

    public static Engineering New(string name) => new(Guid.NewGuid(), 0, name, "", [], []);
}

public sealed class CheckedProject
{
    public Engineering Data { get; }
    private readonly Dictionary<Guid, Node> _nodes = [];
    public Node Get(Guid id) => _nodes.TryGetValue(id, out var n) ? n :
        throw new InvalidDataException($"引用对象不存在 {id}。");

    private readonly HashSet<string> _collisions = new(StringComparer.Ordinal);
    private static string Prefix(Node n) => n.Id.ToString("N")[..8];
    private string Tag(Node n)
    {
        string key = Prefix(n);
        return "[" + (_collisions.Contains(key) ? n.Id.ToString("N") : key) + "]";
    }

    private static void Field(string value, bool optional = false)
    {
        if (value == null || value.Length > 512 || value.Any(char.IsControl) ||
            value != value.Trim() || (!optional && value == ""))
            throw new InvalidDataException("字段为空、过长、含控制符或首尾空白。");
        for (int i = 0; i < value.Length; i++)
        {
            if (!char.IsSurrogate(value[i])) continue;
            if (!char.IsSurrogatePair(value, i)) throw new InvalidDataException("字段含未配对的 UTF-16 代理项。");
            i++;
        }
    }

    public CheckedProject(Engineering data)
    {
        Data = data;
        if (data.Id == Guid.Empty || data.Revision < 0 || data.Revision == long.MaxValue ||
            data.Nodes.IsDefault || data.Links.IsDefault || data.Nodes.Length > 100000 || data.Links.Length > 200000)
            throw new InvalidDataException("工程标识、修订或集合无效。");
        Field(data.Name);
        Field(data.Notes, true);
        foreach (var n in data.Nodes)
            if (n == null || n.Id == Guid.Empty || n.Id == data.Id || !_nodes.TryAdd(n.Id, n))
                throw new InvalidDataException("工程对象标识缺失或重复。");

        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in data.Nodes)
        {
            string key = Prefix(n);
            if (!prefixes.Add(key)) _collisions.Add(key);
        }
        var used = new Dictionary<(Guid, Kind, int), string>();
        foreach (var n in data.Nodes)
        {
            Field(n.Name);
            Field(n.Model, true);
            Field(n.Dpt, true);
            Kind? parent = n.Parent == Guid.Empty ? null : Get(n.Parent).Kind;
            if (!Enum.IsDefined(n.Kind) || parent != Node.ParentKind(n.Kind))
                throw new InvalidDataException($"{n.Name} 的上级类型错误或结构成环。");
            if (n.Location != Guid.Empty && (n.Kind != Kind.设备 || Get(n.Location).Kind is not (Kind.房间 or Kind.空间))
                || n.Model != "" && n.Kind != Kind.设备)
                throw new InvalidDataException($"{n.Name} 的设备位置或型号无效。");
            if (n.Dpt != "" && (n.Kind != Kind.组地址 || !Regex.IsMatch(n.Dpt, @"^[1-9][0-9]{0,4}\.[0-9]{3}$")
                || !ushort.TryParse(n.Dpt.Split('.')[0], out _)))
                throw new InvalidDataException("组地址 DPT 需留空或填写如 1.001 的编号。");
            int max = Node.Limit(n.Kind);
            if (n.Number < (n.Kind == Kind.设备 ? 1 : 0) || n.Number > max)
                throw new InvalidDataException($"{n.Name} 编号越界，设备从 1 开始，本级最大值 {max}。");
            var key = (n.Parent, n.Kind, n.Number);
            if (max > 0 && !used.TryAdd(key, n.Name))
                throw new InvalidDataException($"{n.Kind}编号 {n.Number} 冲突，涉及 {used[key]} 与 {n.Name}。");
        }
        foreach (var n in data.Nodes)
            if (n.Kind == Kind.组地址 && Address(n) == 0)
                throw new InvalidDataException("0/0/0 为保留地址。");

        data.Configurations?.Validate(this);
        var edges = new HashSet<(Guid, string, Guid)>();
        var devices = new Dictionary<Guid, (string,string,string,string,string)>();
        var groups = new Dictionary<Guid, (string,string)>();
        var origins = new Dictionary<(string,string,Kind), Guid>();
        var objects = new Dictionary<(Guid,string), (string,string,string,int)>();
        foreach (var l in data.Links)
        {
            if (l == null || Get(l.Device).Kind != Kind.设备 || Get(l.Group).Kind != Kind.组地址 ||
                !edges.Add((l.Device, l.InstanceId, l.Group)))
                throw new InvalidDataException("通信对象关联重复、缺失或类型错误。");
            foreach (var f in new[] { l.SourceDevice, l.SourceGroup, l.ProductId, l.InstanceId, l.Object, l.Application, l.Version, l.Definition, l.Type }) Field(f);
            static bool Digest(string? s) => s?.Length == 64 && s.All(char.IsAsciiHexDigit);
            if (l.ProductId != Get(l.Device).Model || !Digest(l.Digest) || l.Catalog != "" && !Digest(l.Catalog) ||
                l.Type != Get(l.Group).Dpt || l.Bits != (l.Type switch
                { "1.001" => 1, "5.001" or "5.010" => 8, _ => -1 }) || l.Bits <= 0)
                throw new InvalidDataException("来源、DPT 或位宽冲突，请核对关联。");
            Consistent(devices, l.Device, (l.Digest, l.Catalog, l.SourceDevice, l.Application, l.Version));
            Consistent(groups, l.Group, (l.Digest, l.SourceGroup));
            Consistent(origins, (l.Digest, l.SourceDevice, Kind.设备), l.Device);
            Consistent(origins, (l.Digest, l.SourceGroup, Kind.组地址), l.Group);
            Consistent(objects, (l.Device,l.InstanceId), (l.Object,l.Definition,l.Type,l.Bits));
        }
    }

    private static void Consistent<K,V>(Dictionary<K,V> map, K key, V value) where K : notnull
    {
        if (!map.TryAdd(key, value) && !EqualityComparer<V>.Default.Equals(map[key], value))
            throw new InvalidDataException("同一来源、对象或应用存在冲突映射。");
    }

    public ushort Address(Node n)
    {
        var middle = Get(n.Parent);
        int high = Get(middle.Parent).Number;
        return n.Kind switch
        {
            Kind.设备 => (ushort)(high << 12 | middle.Number << 8 | n.Number),
            Kind.组地址 => (ushort)(high << 11 | middle.Number << 8 | n.Number),
            _ => throw new InvalidOperationException("仅设备或组地址具有完整地址。")
        };
    }

    public string PathOf(Node n)
    {
        string path = n.Name;
        for (var p = n; p.Parent != Guid.Empty;)
        {
            p = Get(p.Parent);
            path = p.Name + " › " + path;
        }
        return path;
    }

    public string Label(Node n)
    {
        string number = Node.Limit(n.Kind) == 0 ? "" : n.Number.ToString();
        if (n.Kind is Kind.设备 or Kind.组地址)
        {
            var p = Get(n.Parent);
            string sep = n.Kind == Kind.设备 ? "." : "/";
            number = $"{Get(p.Parent).Number}{sep}{p.Number}{sep}{n.Number}";
        }
        string where = n.Location == Guid.Empty ? "" : " @ " + LocationLabel(Get(n.Location));
        string parent = n.Parent == Guid.Empty ? "" : $"  上级 {Tag(Get(n.Parent))}";
        return $"{Tag(n)} {n.Kind} {number}  {PathOf(n)} {n.Model}{n.Dpt}{where}{parent}".TrimEnd();
    }

    public string LocationLabel(Node n) => $"{Tag(n)} {PathOf(n)}";

    public string References(Guid id)
    {
        var direct = Data.Nodes.Where(n => n.Parent == id || n.Location == id).Select(Label);
        var links = Data.Links.Where(l => l.Device == id || l.Group == id)
            .Select(l => $"{Label(Get(l.Device))} · {l.Object} → {Label(Get(l.Group))} ({l.Type})");
        var manual = Data.Devices.SelectMany(d=>d.Associations.Where(a=>a.Group==id || d.Device==id)
            .Select(a=>$"{Label(Get(d.Device))} · {a.Reference} → {Label(Get(a.Group))} ({a.Type}，手工，{(a.Suspended?"停用":"待核实")})"));
        var all = direct.Concat(links).Concat(manual).ToArray();
        return $"{Tag(Get(id))} 直接引用 {all.Length} 项 " + string.Join("、", all.Take(8));
    }
}
