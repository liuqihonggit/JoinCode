namespace JoinCode.Abstractions.Security.Shell;

public sealed record BashPreCheckItem(
    BashSecurityCheckId CheckId,
    string NodeType,
    string Message,
    Func<string, bool> IsMatch,
    string? RuleId = null);

public static class BashPreCheckRegistry {
    public static readonly BashPreCheckItem ControlCharacters = new(
        BashSecurityCheckId.ControlCharacters,
        "CONTROL_CHAR",
        "命令包含控制字符",
        cmd => BashSecurityRegex.ControlCharRegex().IsMatch(cmd));

    public static readonly BashPreCheckItem UnicodeWhitespace = new(
        BashSecurityCheckId.UnicodeWhitespace,
        "UNICODE_WS",
        "命令包含Unicode空白字符",
        cmd => BashSecurityRegex.UnicodeWhitespaceRegex().IsMatch(cmd));

    public static readonly BashPreCheckItem BackslashEscapedWhitespace = new(
        BashSecurityCheckId.BackslashEscapedWhitespace,
        "BACKSLASH_WS",
        "命令包含反斜杠转义空白",
        cmd => BashSecurityRegex.BackslashWhitespaceRegex().IsMatch(cmd));

    public static readonly BashPreCheckItem ZshTildeBracket = new(
        BashSecurityCheckId.ZshDangerousCommands,
        "ZSH_TILDE_BRACKET",
        "命令包含Zsh动态目录语法 ~[",
        cmd => BashSecurityRegex.ZshTildeBracketRegex().IsMatch(cmd));

    public static readonly BashPreCheckItem ZshEqualsExpansion = new(
        BashSecurityCheckId.ZshDangerousCommands,
        "ZSH_EQUALS_EXPANSION",
        "命令包含Zsh等号展开 =cmd",
        cmd => BashSecurityRegex.ZshEqualsExpansionRegex().IsMatch(cmd));

    public static readonly BashPreCheckItem BraceWithQuote = new(
        BashSecurityCheckId.BraceExpansion,
        "BRACE_WITH_QUOTE",
        "命令包含花括号+引号混淆",
        cmd => BashSecurityRegex.BraceWithQuoteRegex().IsMatch(cmd));

    public static readonly BashPreCheckItem[] All = BuildAll();

    private static BashPreCheckItem[] BuildAll() {
        var implementations = new Dictionary<string, BashPreCheckItem>(StringComparer.Ordinal) {
            ["control-characters"] = ControlCharacters,
            ["unicode-whitespace"] = UnicodeWhitespace,
            ["backslash-escaped-whitespace"] = BackslashEscapedWhitespace,
            ["zsh-tilde-bracket"] = ZshTildeBracket,
            ["zsh-equals-expansion"] = ZshEqualsExpansion,
            ["brace-with-quote"] = BraceWithQuote,
        };
        var specs = BashSecurityRuleManifest.Default.Precheck;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<BashPreCheckItem>(specs.Count);
        foreach (var spec in specs) {
            if (!seen.Add(spec.Id)) throw new InvalidOperationException($"[BASH-RULES] 预检规则 id 重复: {spec.Id}");
            if (!implementations.TryGetValue(spec.Id, out var item)) {
                throw new InvalidOperationException($"[BASH-RULES] YAML 预检规则 '{spec.Id}' 没有对应实现");
            }
            if (item.CheckId != spec.CheckId) {
                throw new InvalidOperationException($"[BASH-RULES] 预检规则 '{spec.Id}' 的 check_id 与实现不一致");
            }
            var nodeType = spec.NodeType ?? throw new InvalidOperationException($"[BASH-RULES] 预检规则 '{spec.Id}' 缺少 node_type");
            if (spec.Enabled) result.Add(item with { NodeType = nodeType, Message = spec.Message, RuleId = spec.Id });
        }
        foreach (var id in implementations.Keys) {
            if (!seen.Contains(id)) throw new InvalidOperationException($"[BASH-RULES] YAML 缺少预检规则 '{id}'");
        }
        return [.. result];
    }
}