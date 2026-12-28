using System.Collections.Immutable;
using System.Xml.Linq;

namespace Knx.Projects;

public sealed partial class ParameterSheet
{
    private void ReadLayout(XElement root, EtsProgram app, CancellationToken token)
    {
        var blocks = new HashSet<string>();
        var deps = Parameters.Keys.ToDictionary(k=>k,_=>new HashSet<string>());
        int budget = 100_000;
        void Walk(XElement node, ImmutableArray<ParameterBlock> path, ImmutableArray<BranchTest> conditions)
        {
            token.ThrowIfCancellationRequested();
            if ((budget -= 1 + path.Length + conditions.Length) < 0)
                throw new InvalidDataException("动态布局超限。");
            switch (node.Name.LocalName)
            {
                case "Dynamic":
                case "ChannelIndependentBlock":
                    if (node != root && (node.Parent != root || node.Name.LocalName == "Dynamic"))
                        throw new InvalidDataException("动态容器层级错误。");
                    CheckAttributes(node);
                    break;
                case "ParameterBlock":
                {
                    CheckAttributes(node,"Id","Text","Name");
                    string id = Required(node,"Id");
                    if (!blocks.Add(id)) throw new InvalidDataException("参数块重复。");
                    path = path.Add(new(id,(string?)node.Attribute("Text") ?? (string?)node.Attribute("Name") ?? id));
                    _layout.Add((new("ParameterBlock",id,path),conditions));
                    break;
                }
                case "ParameterRefRef":
                case "ComObjectRefRef":
                {
                    CheckAttributes(node,"RefId");
                    string id = Required(node,"RefId");
                    if (node.HasElements) throw new InvalidDataException("不支持嵌套的动态引用。");
                    if (node.Name.LocalName == "ParameterRefRef")
                    {
                        if (!deps.TryGetValue(id,out var edges)) throw new InvalidDataException($"缺少参数引用 {id}。");
                        foreach (var test in conditions) edges.Add(test.Control);
                    }
                    else
                    {
                        var match = Associations.Lookup(app,id);
                        if (match.Conflict!="" || match.Reference == null || !Objects.ContainsKey(match.Reference.Id))
                            throw new InvalidDataException("动态对象缺失或歧义。"+match.Conflict);
                        id = match.Reference.Id;
                    }
                    _layout.Add((new(node.Name.LocalName,id,path),conditions));
                    return;
                }
                case "choose":
                {
                    CheckAttributes(node,"ParamRefId");
                    string control = Required(node,"ParamRefId");
                    if (!Parameters.TryGetValue(control,out var p)) throw new InvalidDataException("缺少条件参数。");
                    if (p.Domain.Type=="TypeText") throw new InvalidDataException("未支持文本条件。");
                    var cases = new Dictionary<XElement,long?>();
                    var numbers = new HashSet<long>();
                    bool hasDefault = false;
                    foreach (var branch in node.Elements())
                    {
                        CheckAttributes(branch,"test","default");
                        if (branch.Name.LocalName!="when") throw new InvalidDataException("未知条件分支。");
                        if (branch.Attribute("default") != null)
                        {
                            if (hasDefault || branch.Attribute("test") != null || Required(branch,"default") != "true")
                                throw new InvalidDataException("默认条件重复或非法。");
                            hasDefault = true;
                            cases.Add(branch,null);
                            continue;
                        }
                        string raw = Required(branch,"test");
                        p.Domain.Validate(raw);
                        long n = ParameterDomain.Integer(raw);
                        if (!numbers.Add(n)) throw new InvalidDataException("条件重复。");
                        cases.Add(branch,n);
                    }
                    if (numbers.Count == 0) throw new InvalidDataException("缺少明确的条件。");
                    var set = numbers.ToImmutableHashSet();
                    foreach (var (branch,value) in cases)
                    {
                        var next = conditions.Add(new(control,value,set));
                        foreach (var child in branch.Elements()) Walk(child,path,next);
                    }
                    return;
                }
                default: throw new InvalidDataException("未支持动态结构 "+node.Name.LocalName);
            }
            foreach (var child in node.Elements()) Walk(child,path,conditions);
        }

        Walk(root,[],[]);
        // 拓扑消除，不递归展开长依赖链。即使当前分支隐藏也必须检查。
        var downstream = deps.SelectMany(pair=>pair.Value.Select(key=>(key,pair.Key))).ToLookup(x=>x.key,x=>x.Key);
        var ready = new Queue<string>(deps.Keys.Where(k=>deps[k].Count==0));
        int visited = 0;
        while (ready.TryDequeue(out var key))
        {
            visited++;
            foreach (var child in downstream[key])
                if (deps[child].Remove(key) && deps[child].Count == 0) ready.Enqueue(child);
        }
        if (visited != Parameters.Count) throw new InvalidDataException("动态参数循环依赖。");
    }

    public ImmutableArray<LayoutItem> Evaluate(ImmutableDictionary<string,string> overrides)
    {
        foreach (var (id,value) in overrides)
        {
            if (!Parameters.TryGetValue(id,out var p) || p.ReadOnly)
                throw new InvalidDataException($"参数 {id} 不存在或只读。");
            p.Domain.Validate(value);
        }
        var result = ImmutableArray.CreateBuilder<LayoutItem>();
        var seen = new HashSet<(string,string)>();
        var numbers = new HashSet<int>();
        var required = new HashSet<string>();
        foreach (var (item,conditions) in _layout)
        {
            bool show=true;
            foreach (var test in conditions)
            {
                required.Add(test.Control);
                if (!test.Match(overrides.GetValueOrDefault(test.Control,Parameters[test.Control].Default)))
                { show=false; break; }
            }
            if (!show) continue;
            if (!seen.Add((item.Kind,item.Id)) ||
                item.Kind == "ComObjectRefRef" && !numbers.Add(Objects[item.Id].Number))
                throw new InvalidDataException("同时生效的参数、引用或对象编号冲突。");
            result.Add(item);
        }
        if (required.Any(id=>!seen.Contains(("ParameterRefRef",id))))
            throw new InvalidDataException("条件依赖的参数未展示，无法确认有效状态。");
        return result.ToImmutable();
    }
}
