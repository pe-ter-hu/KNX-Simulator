using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Knx.Core.Contracts;

namespace Knx.Offline;

// 只处理仓库内这份无引号的合成表。按列名提取输入，不按编号或断言决定行为。
public sealed class SampleSource : ISampleSource
{
    public IReadOnlyList<Sample> Load(Mode mode, bool withIndex)
    {
        using var stream = typeof(SampleSource).Assembly.GetManifestResourceStream("OFFLINE_CASES.csv")
            ?? throw new InvalidDataException("缺少内置离线样例。");
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
        return Read(reader, mode, withIndex);
    }

    public static IReadOnlyList<Sample> Read(TextReader reader, Mode mode, bool withIndex)
    {
        var names = reader.ReadLine()?.Split(',') ?? throw new InvalidDataException("样例为空。");
        var isLink = mode == Mode.Link;
        int Column(string name) => Array.IndexOf(names, name) is int i && i >= 0
            ? i : throw new InvalidDataException($"缺少输入列 {name}。");
        int[] inputs = new[] { "编号", "会话", "序号", "相对毫秒", "原方向", "字节格式", "原始HEX",
            "手选DPT", "工程DPT候选", "关联号" }.Select(Column).ToArray();
        var samples = new List<Sample>();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(',');
            if (fields.Length <= inputs.Max()) throw new InvalidDataException("样例输入列不完整。");
            string At(int n) => fields[inputs[n]];
            if (At(1) != (isLink ? "L" : "R")) continue;
            if (At(5) != (isLink ? "cEMI" : "TP1") || At(4) is not ("RX" or "TX")
                || !int.TryParse(At(2), out var seq) || seq != samples.Count + 1
                || !int.TryParse(At(3), out var ms) || ms < (samples.LastOrDefault()?.RelativeMs ?? 0))
                throw new InvalidDataException($"样例 {At(0)} 的顺序、时钟、方向或格式错误。");
            var bytes = At(6).Split(' ').Select(token =>
                token.Length == 2 && byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)
                    ? b : throw new InvalidDataException($"样例 {At(0)} 含非法字节。")).ToImmutableArray();
            samples.Add(new(At(0), seq, ms, Enum.Parse<Direction>(At(4)), Enum.Parse<RawFormat>(At(5)),
                bytes, At(7), withIndex ? At(8) : "", At(9)));
        }
        if (samples.Count == 0) throw new InvalidDataException("没有可用的离线输入。");
        return samples.AsReadOnly();
    }
}
