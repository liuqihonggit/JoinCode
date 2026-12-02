namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 只读命令验证 — 与 TS readOnlyValidation.ts 核心逻辑对齐
/// 判断 PowerShell 命令是否可以自动放行（只读），不需要用户确认
/// 核心原则：fail-closed，任何不确定情况默认拒绝
/// </summary>
public static partial class PsReadOnlyValidation {
    /// <summary>
    /// 判断整条命令是否为只读命令
    /// </summary>
    public static bool IsReadOnlyCommand(string command) {
        if (string.IsNullOrWhiteSpace(command)) return false;

        var parsed = PsAstParser.Parse(command);
        return IsReadOnlyCommand(command, parsed);
    }

    /// <summary>
    /// 判断整条命令是否为只读命令（带预解析结果）
    /// </summary>
    public static bool IsReadOnlyCommand(string command, PsParsedCommand parsed) {
        if (!parsed.Valid) return false;

        // 安全标志检查 — 含脚本块、子表达式、可展开字符串、splatting、成员调用、赋值、stop-parsing → 拒绝
        var flags = PsAstParser.DeriveSecurityFlags(parsed);
        if (flags.HasScriptBlocks || flags.HasSubExpressions || flags.HasExpandableStrings
            || flags.HasSplatting || flags.HasMemberInvocations || flags.HasAssignments
            || flags.HasStopParsing) {
            return false;
        }

        // 逐语句验证
        foreach (var statement in parsed.Statements) {
            if (!IsStatementReadOnly(statement, command)) {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 判断单个语句是否为只读
    /// </summary>
    private static bool IsStatementReadOnly(PsStatement statement, string originalCommand) {
        // 拒绝含嵌套命令的语句
        if (statement.NestedCommands.Length > 0) return false;

        // 文件重定向检查
        foreach (var redir in statement.Redirections) {
            // > $null 允许，其他文件重定向拒绝
            if (!redir.IsMerging && !string.IsNullOrEmpty(redir.Target)) {
                var target = redir.Target.Trim();
                if (!target.Equals("$null", StringComparison.OrdinalIgnoreCase)
                    && !target.Equals("[NullString]::Value", StringComparison.OrdinalIgnoreCase)) {
                    return false;
                }
            }
        }

        // 管道段验证
        var commands = statement.Commands;
        if (commands.Length == 0) return false;

        for (var i = 0; i < commands.Length; i++) {
            var cmd = commands[i];

            if (i == 0) {
                // 管道首命令必须通过白名单验证
                if (!IsAllowlistedCommand(cmd, originalCommand)) return false;
            } else {
                // 管道后续命令：安全输出 cmdlet（无参数）直接放行，否则需通过白名单验证
                if (IsSafeOutputCommand(cmd.Name) && cmd.Args.Length == 0) continue;
                if (!IsAllowlistedCommand(cmd, originalCommand)) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 判断单个命令是否在白名单中且通过标志验证
    /// </summary>
    private static bool IsAllowlistedCommand(PsCommandElement cmd, string originalCommand) {
        // nameType 门控 — application 类型（含路径字符）默认拒绝
        if (cmd.NameType == PsCommandNameType.Application) {
            return IsSafeExternalExe(cmd.Name);
        }

        // 白名单查找
        var config = LookupAllowlist(cmd.Name);
        if (config is null) return false;

        // 正则约束检查
        if (config.RegexPattern is not null) {
            try {
                if (!System.Text.RegularExpressions.Regex.IsMatch(
                    originalCommand, config.RegexPattern,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
                    return false;
                }
            } catch (System.Text.RegularExpressions.RegexParseException) {
                return false;
            }
        }

        // 额外危险回调
        if (config.AdditionalCheck is not null && config.AdditionalCheck(originalCommand, cmd)) {
            return false;
        }

        // 参数元素类型白名单 — 仅允许 StringConstant 和 Parameter
        foreach (var elementType in cmd.ElementTypes) {
            if (elementType != PsElementType.StringConstant
                && elementType != PsElementType.Parameter) {
                return false;
            }
        }

        // argLeaksValue 守卫 — 输出类命令需检查参数是否泄露敏感值
        if (config.CheckArgLeaks && ArgLeaksValue(cmd)) {
            return false;
        }

        // 标志验证
        if (!ValidateFlags(cmd, config)) {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 检测命令参数是否可能泄露敏感值
    /// </summary>
    private static bool ArgLeaksValue(PsCommandElement cmd) {
        for (var i = 0; i < cmd.Args.Length; i++) {
            var arg = cmd.Args[i];
            var elementType = i + 1 < cmd.ElementTypes.Length
                ? cmd.ElementTypes[i + 1]
                : PsElementType.Other;

            // 非安全类型直接拒绝
            if (elementType != PsElementType.StringConstant && elementType != PsElementType.Parameter) {
                return true;
            }

            // 冒号绑定参数值检查（-InputObject:$env:SECRET）
            if (arg.StartsWith('-') && arg.Contains(':')) {
                var colonIdx = arg.IndexOf(':', 1);
                if (colonIdx > 0 && colonIdx + 1 < arg.Length
                    && ContainsMetaChars(arg[(colonIdx + 1)..])) {
                    return true;
                }
            }

            // 文本元字符检测
            if (elementType == PsElementType.StringConstant && ContainsMetaChars(arg)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检查文本是否含元字符（$、(、@、{、[）
    /// </summary>
    private static bool ContainsMetaChars(string text) {
        return text.Contains('$') || text.Contains('(') || text.Contains('@')
            || text.Contains('{') || text.Contains('[');
    }

    /// <summary>
    /// 验证命令标志是否在安全列表中
    /// </summary>
    private static bool ValidateFlags(PsCommandElement cmd, PsAllowlistConfig config) {
        if (config.AllowAllFlags) return true;

        // 无 safeFlags 则拒绝所有标志
        if (config.SafeFlags is null || config.SafeFlags.Count == 0) {
            foreach (var arg in cmd.Args) {
                if (arg.StartsWith('-')) return false;
            }
            return true;
        }

        // 逐个验证标志
        foreach (var arg in cmd.Args) {
            if (!arg.StartsWith('-')) continue;

            // 去除冒号绑定的值
            var colonIdx = arg.IndexOf(':', 1);
            var flagPart = colonIdx > 0 ? arg[..colonIdx] : arg;

            // 检查是否在安全列表或通用参数中
            if (!config.SafeFlags.Contains(flagPart.ToLowerInvariant())
                && !CommonParameters.Contains(flagPart.ToLowerInvariant())) {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 查找白名单配置
    /// </summary>
    private static PsAllowlistConfig? LookupAllowlist(string name) {
        var lower = name.ToLowerInvariant();

        // 直接查找
        if (CmdletAllowlist.TryGetValue(lower, out var config)) return config;

        // 别名解析后查找
        var canonical = PsAliases.ResolveToCanonical(lower);
        if (CmdletAllowlist.TryGetValue(canonical, out config)) return config;

        return null;
    }

    /// <summary>
    /// 判断是否为安全输出命令
    /// </summary>
    private static bool IsSafeOutputCommand(string name) {
        return SafeOutputCmdlets.Contains(name.ToLowerInvariant())
            || SafeOutputCmdlets.Contains(PsAliases.ResolveToCanonical(name.ToLowerInvariant()));
    }

    /// <summary>
    /// 判断外部 exe 是否安全（仅 where.exe 豁免）
    /// </summary>
    private static bool IsSafeExternalExe(string name) {
        return name.Equals("where.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断命令是否改变工作目录
    /// </summary>
    public static bool IsCwdChangingCmdlet(string name) {
        return CwdChangingCmdlets.Contains(name.ToLowerInvariant())
            || CwdChangingCmdlets.Contains(PsAliases.ResolveToCanonical(name.ToLowerInvariant()));
    }

    #region 常量

    /// <summary>
    /// 安全输出 cmdlet（仅 Out-Null）— 委托 <c>resources/guard/ps_readonly_validation.yml</c>
    /// </summary>
    private static readonly FrozenSet<string> SafeOutputCmdlets = PsReadOnlyValidationData.Default.SafeOutputCmdlets;

    /// <summary>
    /// 改变工作目录的 cmdlet — 委托 <c>resources/guard/ps_readonly_validation.yml</c>
    /// </summary>
    private static readonly FrozenSet<string> CwdChangingCmdlets = PsReadOnlyValidationData.Default.CwdChangingCmdlets;

    /// <summary>
    /// PS 通用参数 — 所有 cmdlet 共有，标志验证时自动豁免 — 委托 <c>resources/guard/ps_readonly_validation.yml</c>
    /// </summary>
    private static readonly FrozenSet<string> CommonParameters = PsReadOnlyValidationData.Default.CommonParameters;

    /// <summary>
    /// 只读 cmdlet 白名单 — 委托 <c>resources/guard/ps_readonly_validation.yml</c> 的 <c>cmdlets</c>
    /// </summary>
    private static readonly FrozenDictionary<string, PsAllowlistConfig> CmdletAllowlist =
        PsReadOnlyValidationData.Default.Cmdlets;

    #endregion

}

/// <summary>
/// 白名单命令配置 — 对应 TS 的 CommandConfig
/// </summary>
public sealed class PsAllowlistConfig {
    /// <summary>允许的安全标志列表</summary>
    public FrozenSet<string> SafeFlags { get; init; } = FrozenSet<string>.Empty;

    /// <summary>是否允许所有标志</summary>
    public bool AllowAllFlags { get; init; }

    /// <summary>正则约束模式</summary>
    public string? RegexPattern { get; init; }

    /// <summary>额外危险检查回调</summary>
    public Func<string, PsCommandElement, bool>? AdditionalCheck { get; init; }

    /// <summary>是否检查参数泄露值</summary>
    public bool CheckArgLeaks { get; init; }
}