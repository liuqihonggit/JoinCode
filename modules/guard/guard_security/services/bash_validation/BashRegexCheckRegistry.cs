namespace JoinCode.Abstractions.Security.Shell;


/// <summary>
/// Bash 正则检查注册表 — 汇总所有基于正则/模式匹配的 Bash 安全检查项
/// </summary>
public static partial class BashRegexCheckRegistry {
    /// <summary>
    /// Bash/Zsh 命令前缀跳过 token — 这些 token 不作为实际命令,仅修饰后续命令
    /// 规则数据见 resources/guard/bash_regex_checks.yml
    /// </summary>
    private static FrozenSet<string> CommandPrefixSkips => BashRegexChecksData.Default.CommandPrefixSkips;

    /// <summary>
    /// 全部已注册的 Bash 正则检查项数组
    /// </summary>
    private static readonly BashRegexCheckItem[] RawAll =
    [
        new(BashSecurityCheckId.ControlCharacters,
            "命令包含非打印控制字符，可能用于绕过安全检查",
            cmd => BashSecurityRegex.ControlCharRegex().IsMatch(cmd)
                ? Fail(BashSecurityCheckId.ControlCharacters, "命令包含非打印控制字符，可能用于绕过安全检查", true)
                : Safe()),

        new(BashSecurityCheckId.IncompleteCommands,
            "命令可能是不完整片段",
            cmd =>
            {
                var trimmed = cmd.TrimStart();
                if (cmd.Length > 0 && cmd[0] == '\t')
                    return Fail(BashSecurityCheckId.IncompleteCommands, "命令以制表符开头，可能是不完整片段", true);
                if (trimmed.StartsWith('-'))
                    return Fail(BashSecurityCheckId.IncompleteCommands, "命令以标志开头，可能是不完整片段", true);
                if (trimmed.StartsWith("&&") || trimmed.StartsWith("||") ||
                    trimmed.StartsWith(";") || trimmed.StartsWith(">>") ||
                    trimmed.StartsWith(">") || trimmed.StartsWith("<"))
                    return Fail(BashSecurityCheckId.IncompleteCommands, "命令以操作符开头，可能是续行", true);
                return Safe();
            }),

        new(BashSecurityCheckId.CommandSubstitution,
            "命令包含命令替换",
            cmd =>
            {
                if (HasUnescapedChar(cmd, '`'))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含反引号（`）用于命令替换", true);
                if (BashSecurityRegex.ProcessSubstitutionInRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含进程替换 <()", true);
                if (BashSecurityRegex.ProcessSubstitutionOutRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含进程替换 >()", true);
                if (BashSecurityRegex.ZshProcessSubstitutionRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含Zsh进程替换 =()", true);
                if (BashSecurityRegex.ZshEqualsExpansionRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含Zsh equals展开(=cmd)", true);
                if (BashSecurityRegex.CommandSubstitutionRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含$() 命令替换", true);
                if (BashSecurityRegex.BraceParameterExpansionRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含${} 参数替换", true);
                if (BashSecurityRegex.OldArithmeticExpansionRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含$[] 旧式算术展开", true);
                if (BashSecurityRegex.ZshTildeBracketRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含Zsh参数展开 ~[", true);
                if (BashSecurityRegex.ZshGlobQualifierERegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含Zsh glob限定符 (e:", true);
                if (BashSecurityRegex.ZshGlobQualifierPlusRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含Zsh glob限定符 (+", true);
                if (BashSecurityRegex.ZshAlwaysBlockRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含Zsh always块", true);
                if (BashSecurityRegex.PowerShellCommentRegex().IsMatch(cmd))
                    return Fail(BashSecurityCheckId.CommandSubstitution, "命令包含PowerShell注释语法", true);
                return Safe();
            }),

        new(BashSecurityCheckId.IfsInjection,
            "命令包含IFS变量使用，可能绕过安全验证",
            cmd => (cmd.Contains("$IFS", StringComparison.Ordinal) ||
                    BashSecurityRegex.IfsBraceReferenceRegex().IsMatch(cmd))
                ? Fail(BashSecurityCheckId.IfsInjection, "命令包含IFS变量使用，可能绕过安全验证", true)
                : Safe()),

        new(BashSecurityCheckId.ProcEnvironAccess,
            "命令访问 /proc/*/environ，可能暴露敏感环境变量",
            cmd => BashSecurityRegex.ProcEnvironRegex().IsMatch(cmd)
                ? Fail(BashSecurityCheckId.ProcEnvironAccess, "命令访问 /proc/*/environ，可能暴露敏感环境变量")
                : Safe()),

        new(BashSecurityCheckId.ZshDangerousCommands,
            "命令使用Zsh特有命令，可能绕过安全检查",
            cmd =>
            {
                var trimmed = cmd.Trim();
                var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var baseCmd = "";
                foreach (var token in tokens)
                {
                    if (BashSecurityRegex.EnvAssignmentPrefixRegex().IsMatch(token)) continue;
                    if (CommandPrefixSkips.Contains(token)) continue;
                    baseCmd = token;
                    break;
                }
                if (BashSecurityConstants.ZshDangerousBuiltins.Contains(baseCmd))
                    return Fail(BashSecurityCheckId.ZshDangerousCommands, $"命令使用Zsh特有命令 '{baseCmd}'，可能绕过安全检查", true);
                if (baseCmd.Equals("fc", StringComparison.OrdinalIgnoreCase) &&
                    BashSecurityRegex.WhitespaceDashThenERegex().IsMatch(trimmed))
                    return Fail(BashSecurityCheckId.ZshDangerousCommands, "命令使用 'fc -e'，可通过编辑器执行任意命令", true);
                return Safe();
            }),

        new(BashSecurityCheckId.BackslashEscapedWhitespace,
            "命令包含反斜杠转义空白，可能改变命令解析",
            cmd => HasBackslashEscapedWhitespace(cmd)
                ? Fail(BashSecurityCheckId.BackslashEscapedWhitespace, "命令包含反斜杠转义空白，可能改变命令解析", true)
                : Safe()),

        new(BashSecurityCheckId.BackslashEscapedOperators,
            "命令包含反斜杠转义操作符（;|&<>），可能隐藏命令结构",
            cmd => HasBackslashEscapedOperator(cmd)
                ? Fail(BashSecurityCheckId.BackslashEscapedOperators, "命令包含反斜杠转义操作符（;|&<>），可能隐藏命令结构", true)
                : Safe()),

        new(BashSecurityCheckId.UnicodeWhitespace,
            "命令包含Unicode空白字符，可能导致解析不一致",
            cmd => BashSecurityRegex.UnicodeWhitespaceRegex().IsMatch(cmd)
                ? Fail(BashSecurityCheckId.UnicodeWhitespace, "命令包含Unicode空白字符，可能导致解析不一致", true)
                : Safe()),

        new(BashSecurityCheckId.BraceExpansion,
            "命令包含花括号展开，可能改变命令解析",
            cmd => CheckBraceExpansion(cmd)),

        new(BashSecurityCheckId.ObfuscatedFlags,
            "命令包含混淆标志，可能绕过安全检查",
            cmd => CheckObfuscatedFlags(cmd)),

        new(BashSecurityCheckId.ShellMetacharacters,
            "命令包含Shell元字符",
            cmd => CheckShellMetacharacters(cmd)),

        new(BashSecurityCheckId.DangerousVariables,
            "命令包含危险变量上下文",
            cmd => CheckDangerousVariables(cmd)),

        new(BashSecurityCheckId.MidWordHash,
            "命令包含词中井号",
            cmd => CheckMidWordHash(cmd)),

        new(BashSecurityCheckId.GitCommitSubstitution,
            "git commit消息包含命令替换",
            cmd => CheckGitCommit(cmd)),

        new(BashSecurityCheckId.Newlines,
            "命令包含换行符，可能分隔多个命令",
            cmd => CheckNewlines(cmd)),

        new(BashSecurityCheckId.InputRedirection,
            "命令包含重定向，可能读写任意文件",
            cmd => CheckRedirections(cmd)),

        new(BashSecurityCheckId.CommentQuoteDesync,
            "命令包含注释中引号，可能导致引号追踪失同步",
            cmd => CheckCommentQuoteDesync(cmd)),

        new(BashSecurityCheckId.QuotedNewline,
            "命令包含引号内换行+井号，可能隐藏参数",
            cmd => CheckQuotedNewline(cmd)),

        new(BashSecurityCheckId.MalformedTokenInjection,
            "命令包含畸形Token+命令分隔符，可能被误解析",
            cmd => CheckMalformedTokenInjection(cmd)),
    ];

    /// <summary>全部已注册的 Bash 正则检查项数组（顺序与消息来自 bash_security_rules.yml）。</summary>
    public static readonly BashRegexCheckItem[] All = BuildAll();

    private static BashRegexCheckItem[] BuildAll() {
        var rawById = RawAll.ToDictionary(i => ToRuleId(i.CheckId), StringComparer.Ordinal);
        var specs = BashSecurityRuleManifest.Default.Regex;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<BashRegexCheckItem>(specs.Count);
        foreach (var spec in specs) {
            if (!seen.Add(spec.Id)) throw new InvalidOperationException($"[BASH-RULES] 正则规则 id 重复: {spec.Id}");
            if (!rawById.TryGetValue(spec.Id, out var raw)) {
                throw new InvalidOperationException($"[BASH-RULES] YAML 正则规则 '{spec.Id}' 没有对应实现");
            }
            if (raw.CheckId != spec.CheckId) {
                throw new InvalidOperationException($"[BASH-RULES] 正则规则 '{spec.Id}' 的 check_id 与实现不一致");
            }
            if (spec.Enabled) result.Add(raw with { Message = spec.Message });
        }
        foreach (var id in rawById.Keys) {
            if (!seen.Contains(id)) throw new InvalidOperationException($"[BASH-RULES] YAML 缺少正则规则 '{id}'");
        }
        return [.. result];
    }

    private static string ToRuleId(BashSecurityCheckId id) {
        var name = id.ToString();
        var sb = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++) {
            var c = name[i];
            if (char.IsUpper(c)) {
                if (i > 0 && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) sb.Append('-');
                sb.Append(char.ToLowerInvariant(c));
            } else {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>Shell 控制/重定向运算符 — 规则数据见 resources/guard/bash_regex_checks.yml</summary>
    private static FrozenSet<char> ShellOperators => BashRegexChecksData.Default.ShellOperators;
}
