using System.Collections.Immutable;
using System.Globalization;
using System.Xml.Linq;

namespace Knx.Projects;

// 全部为原包的只读投影，不参与产品库序列化。枚举键与显示文字分离。
public sealed record ParameterDomain(string TypeId, string Type, int Bits, long Minimum, long Maximum,
    ImmutableDictionary<string,string> Choices)
{
    internal static long Integer(string value)
    {
        if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
            || value != n.ToString(CultureInfo.InvariantCulture))
            throw new InvalidDataException("需要规范的十进制原值。");
        return n;
    }

    public void Validate(string value)
    {
        if (Type=="TypeText")
        {
            if (value==null || value.Length>Bits/8 || value.Any(c=>c<' ' || c>'~'))
                throw new InvalidDataException("文本需为限定长度内的可打印 ASCII 原值。");
            return;
        }
        long n = Integer(value);
        if (n < Minimum || n > Maximum || Choices.Count != 0 && !Choices.ContainsKey(value))
            throw new InvalidDataException($"{TypeId} 原值 {value} 不在允许范围或枚举中。");
    }
}

public sealed record ParameterInfo(string Id, string Definition, string Text, string Unit,
    string Original, string? ReferenceValue, ParameterDomain Domain, bool ReadOnly)
{
    public string Default => ReferenceValue ?? Original;
}

public sealed record FlagInfo(string? Definition, string? Reference, bool Locked)
{
    public string? InheritedValue => Reference ?? Definition;
}

public sealed record ObjectInfo(string Id, string Definition, int Number, string Name, string Text,
    string Function, string Size, string Dpt, string? Priority, ImmutableDictionary<string,FlagInfo> Flags)
{
    public int? Bits => Associations.Width(Size);
}

public sealed record ParameterBlock(string Id, string Title);
public sealed record LayoutItem(string Kind, string Id, ImmutableArray<ParameterBlock> Path);
internal sealed record BranchTest(string Control, long? EqualsValue, ImmutableHashSet<long> OtherCases)
{
    public bool Match(string raw)
    {
        long n = ParameterDomain.Integer(raw);
        return EqualsValue.HasValue ? n == EqualsValue : !OtherCases.Contains(n);
    }
}

public sealed partial class ParameterSheet
{
    public ProductEntry Product { get; }
    public ImmutableDictionary<string,ParameterInfo> Parameters { get; }
    public ImmutableDictionary<string,ObjectInfo> Objects { get; }
    private readonly List<(LayoutItem Item, ImmutableArray<BranchTest> Conditions)> _layout = [];

    public static ParameterSheet Read(ProductLibrary library, ProductEntry product, string file,
        CancellationToken token = default)
    {
        // 复用同一次归档读取和已核验的应用，避免预检后文件被替换。
        _ = library.Fields(product);
        XElement? xml = null;
        var package = ProductPackage.Read(file, token, inspectApplications: applications =>
            xml = applications.GetValueOrDefault(product.Key.Application));
        if (xml == null || product.Limit != "" || package.Source.Digest != product.Digest ||
            !package.Entries.Any(e => e.Key == product.Key && e.Fingerprint == product.Fingerprint))
            throw new InvalidDataException("原包、固定定义或产品支持范围不符。");
        return new(product, xml, package.Source.Programs[product.Key.Application], token);
    }

    public void CheckStored(DeviceConfiguration config)
    {
        if (config.Key!=Product.Key || config.Fingerprint!=Product.Fingerprint || config.Digest!=Product.Digest)
            throw new InvalidDataException("配置与同版原包证据不符。");
        foreach (var p in config.Parameters)
        {
            if (!Parameters.TryGetValue(p.Reference,out var info) || info.Definition!=p.Definition || info.ReadOnly)
                throw new InvalidDataException("已存参数引用或权限不符。");
            info.Domain.Validate(p.Raw);
        }
        foreach (var f in config.Flags)
            if (!Objects.TryGetValue(f.Reference,out var o) || o.Definition!=f.Definition ||
                !o.Flags.TryGetValue(f.Flag,out var flag) || flag.Locked || flag.InheritedValue==null)
                throw new InvalidDataException("已存通信标志来源或权限不符。");
        foreach (var a in config.Associations)
            if (!Objects.TryGetValue(a.Reference,out var o) || o.Definition!=a.Definition ||
                o.Bits!=a.Bits || Associations.Normalize(o.Dpt)!=a.Type)
                throw new InvalidDataException("已存关联与产品定义不符。");
        _ = Evaluate(config.Parameters.ToImmutableDictionary(p=>p.Reference,p=>p.Raw));
    }

    private static string Required(XElement node, string name)
    {
        string? value = (string?)node.Attribute(name);
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value != value.Trim() || value.Any(char.IsControl))
            throw new InvalidDataException($"{node.Name.LocalName} 的 {name} 缺失或非法。");
        return value;
    }

    private static void CheckAttributes(XElement node, params string[] allowed)
    {
        if (node.Attributes().Any(a => !a.IsNamespaceDeclaration &&
                (a.Name.Namespace != XNamespace.None || !allowed.Contains(a.Name.LocalName))) ||
            node.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
            throw new InvalidDataException($"{node.Name.LocalName} 含未支持的属性或文本。");
    }

    private static ParameterDomain Domain(XElement node)
    {
        CheckAttributes(node, "Id","Name");
        var id = Required(node,"Id");
        if (node.Elements().Count() != 1) throw new InvalidDataException($"类型 {id} 必须具有唯一声明。");
        var t = node.Elements().First();
        var width = ParameterDomain.Integer(Required(t,"SizeInBit"));
        if (t.Name.LocalName=="TypeText")
        {
            CheckAttributes(t,"SizeInBit");
            if (t.HasElements || width is <8 or >4096 || width%8!=0)
                throw new InvalidDataException("文本长度或编码声明不支持。");
            return new(id,"TypeText",(int)width,0,width/8,ImmutableDictionary<string,string>.Empty);
        }
        if (width is < 1 or > 32) throw new InvalidDataException("仅支持 1 至 32 位整数及枚举。");
        int bits = (int)width;
        if (t.Name.LocalName == "TypeNumber")
        {
            CheckAttributes(t,"Type","SizeInBit","minInclusive","maxInclusive");
            string type = Required(t,"Type");
            if (type is not ("signedInt" or "unsignedInt") || t.HasElements)
                throw new InvalidDataException("数值类型未支持。");
            var min = ParameterDomain.Integer(Required(t,"minInclusive"));
            var max = ParameterDomain.Integer(Required(t,"maxInclusive"));
            long limit = 1L << (type == "signedInt" ? bits - 1 : bits);
            if (min > max || min < (type == "signedInt" ? -limit : 0) || max >= limit)
                throw new InvalidDataException("范围与位宽不符。");
            return new(id,type,bits,min,max,ImmutableDictionary<string,string>.Empty);
        }
        if (t.Name.LocalName != "TypeRestriction" || Required(t,"Base") != "Value" || !t.HasElements)
            throw new InvalidDataException($"类型 {id} 缺少可验证的枚举或整数定义。");
        CheckAttributes(t,"Base","SizeInBit");
        var choices = ImmutableDictionary.CreateBuilder<string,string>();
        foreach (var option in t.Elements())
        {
            CheckAttributes(option,"Id","Text","Value");
            string raw = Required(option,"Value");
            var value = ParameterDomain.Integer(raw);
            if (option.Name.LocalName != "Enumeration" || option.HasElements || value < 0 ||
                value >= 1L << bits || !choices.TryAdd(raw, Required(option,"Text")))
                throw new InvalidDataException("枚举值重复、越界或结构不支持。");
        }
        return new(id,"Enumeration",bits,0,(1L << bits)-1,choices.ToImmutable());
    }

    private static readonly string[] FlagNames = ["CommunicationFlag","ReadFlag","WriteFlag",
        "TransmitFlag","UpdateFlag","ReadOnInitFlag"];

    private static ObjectInfo InspectObject(XElement definition, XElement reference)
    {
        string? Value(string key) => (string?)reference.Attribute(key) ?? (string?)definition.Attribute(key);
        string? Flag(XElement node, string name) => (string?)node.Attribute(name) switch
        {
            null => null, "Enabled" => "Enabled", "Disabled" => "Disabled",
            _ => throw new InvalidDataException("不支持的标志值。")
        };
        bool Locked(XElement node,string name) => (string?)node.Attribute(name + "Locked") switch
        {
            null or "0" or "false" => false, "true" or "1" => true,
            _ => throw new InvalidDataException("未知锁定声明。")
        };
        string[] common = ["Id","Text","FunctionText","ObjectSize","DatapointType","Priority",
            ..FlagNames, ..FlagNames.Select(f => f+"Locked")];
        CheckAttributes(definition,[..common,"Number","Name"]);
        CheckAttributes(reference,[..common,"RefId"]);
        var number = ParameterDomain.Integer(Required(definition,"Number"));
        if (number is < 0 or > 65535 || Value("Priority") is not (null or "Low" or "High" or "Alert"))
            throw new InvalidDataException("对象编号或优先级未支持。");
        return new(Required(reference,"Id"),Required(definition,"Id"),(int)number,
            (string?)definition.Attribute("Name") ?? "",Value("Text") ?? "",Value("FunctionText") ?? "",
            Value("ObjectSize") ?? "",Value("DatapointType") ?? "",Value("Priority"),
            FlagNames.ToImmutableDictionary(f => f,f => new FlagInfo(Flag(definition,f),Flag(reference,f),
                Locked(definition,f) || Locked(reference,f))));
    }

    private ParameterSheet(ProductEntry product, XElement xml, EtsProgram app, CancellationToken token)
    {
        Product = product;
        var ns = xml.Name.Namespace;
        var data = xml.Element(ns+"Static")!;
        if (xml.Elements(ns+"Dynamic").Count() != 1 ||
            xml.Descendants().Any(x => x.Name.LocalName.Contains("Script",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("动态区缺失、重复或需要脚本。");
        var ids = new HashSet<string>();
        Dictionary<string,XElement> Table(string parent,string type)
        {
            var nodes = data.Elements(ns+parent).ToArray();
            if (nodes.Length > 1 || nodes.Elements().Any(e => e.Name.LocalName != type) ||
                nodes.Elements().Count() != xml.Descendants(ns+type).Count())
                throw new InvalidDataException($"{type} 容器重复或存在嵌套项。");
            var result = new Dictionary<string,XElement>();
            foreach (var item in nodes.Elements())
            {
                token.ThrowIfCancellationRequested();
                var id = Required(item,"Id");
                if (!ids.Add(id) || id.StartsWith("M-",StringComparison.Ordinal) &&
                    !id.StartsWith(app.Id+"_",StringComparison.Ordinal))
                    throw new InvalidDataException($"身份重复或不属于当前应用 {id}。");
                result.Add(id,item);
            }
            return result;
        }
        var types = Table("ParameterTypes","ParameterType").ToDictionary(p=>p.Key,p=>Domain(p.Value));
        var parameters = Table("Parameters","Parameter");
        var refs = Table("ParameterRefs","ParameterRef");
        var values = ImmutableDictionary.CreateBuilder<string,ParameterInfo>();
        var targets = new HashSet<string>();
        foreach (var (id,r) in refs)
        {
            CheckAttributes(r,"Id","RefId","Text","Value","Access");
            var target = Required(r,"RefId");
            if (r.HasElements || !targets.Add(target) || !parameters.TryGetValue(target,out var p) ||
                !types.TryGetValue(Required(p,"ParameterType"),out var domain))
                throw new InvalidDataException($"参数引用 {id} 缺失、重复指向或类型不明。");
            CheckAttributes(p,"Id","ParameterType","Name","Text","Value","Access","SuffixText");
            if (p.Elements().Any(x=>x.Name.LocalName!="Memory" || x.HasElements) || p.Elements().Count()>1)
                throw new InvalidDataException("参数子结构未支持。");
            static bool ReadOnly(XElement element) => (string?)element.Attribute("Access") switch
            {
                null or "ReadWrite" => false, "Read" => true,
                _ => throw new InvalidDataException("参数权限未支持。")
            };
            var info = new ParameterInfo(id,target,(string?)r.Attribute("Text") ?? (string?)p.Attribute("Text") ??
                (string?)p.Attribute("Name") ?? target,(string?)p.Attribute("SuffixText") ?? "",
                (string?)p.Attribute("Value") ?? throw new InvalidDataException("缺少参数默认值。"),(string?)r.Attribute("Value"),domain, ReadOnly(p) | ReadOnly(r));
            domain.Validate(info.Original);
            domain.Validate(info.Default);
            values.Add(id,info);
        }
        if (parameters.Count != values.Count) throw new InvalidDataException("存在未核实引用的参数。");
        Parameters = values.ToImmutable();
        var definitions = Table("ComObjectTable","ComObject");
        var objects = Table("ComObjectRefs","ComObjectRef");
        Objects = objects.ToImmutableDictionary(p=>p.Key, p=>
        {
            var match = Associations.Lookup(app,p.Key);
            if (match.Conflict!="" || match.Definition == null || match.Definition.Id != Required(p.Value,"RefId"))
                throw new InvalidDataException("通信对象引用歧义或缺失。"+match.Conflict);
            return InspectObject(definitions[match.Definition.Id], p.Value);
        });
        ReadLayout(xml.Element(ns+"Dynamic")!,app,token);
    }
}
