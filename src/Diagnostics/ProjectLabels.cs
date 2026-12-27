using System.Text;
using System.Text.RegularExpressions;

namespace Knx.Diagnostics;

// 业务名称例外只限工程标签。会话、接口、版本、候选等证据仍按原规则拒绝。
internal static class ProjectLabels
{
    private static readonly string[] Restricted = ["password", "secret", "token=", "key=", "密码", "口令", "密钥"];
    private static readonly Regex Assignment = new(
        """(?:password|passwd|pwd|secret|token|key|pin|密码|口令|密钥|令牌|凭据|验证码)\s*["']?\s*[:=]|\bBearer\s+\S|://[^/\s]+:[^/\s]+@|-----BEGIN .*PRIVATE KEY-----""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex BusinessTerm = new(
        @"(?:密码|口令|密钥)(?:键盘|面板|按键|输入器|读卡器|开关|锁|门禁|验证|状态|按钮|通道|指示灯|模块)|(?:password|secret)\s*(?:keypad|panel|button|lock|switch|keyboard)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static void ValidateField(string text, string field, bool label = false)
    {
        if (text.Length > 1024 || text.Any(char.IsControl))
            throw new InvalidDataException($"{field}含控制字符或过长。");
        if (text.Length == 0) return;
        string check = text.Normalize(NormalizationForm.FormKC);
        bool assignment = Assignment.IsMatch(check);
        if (label) check = BusinessTerm.Replace(check, "");
        if (assignment || Restricted.Any(key => check.Contains(key, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"{field}疑含敏感凭据，已拒绝保存或读取，请检查原始资料。");
    }

    internal static void Validate(ProjectTag? tag)
    {
        if (tag == null) return;
        ValidateField(tag.Name, "工程名称", true);
        ValidateField(tag.Source, "源名称", true);
        ValidateField(tag.Target, "目标名称", true);
        ValidateField(tag.Revision, "工程版本");
        if (tag.Detail is not { } detail) return;
        ValidateField(detail.Objects, "对象摘要", true);
        ValidateField(detail.Evidence, "候选来源");
        ValidateField(detail.Problem, "关联提示");
        ValidateField(detail.Display, "工程组址");
    }
}
