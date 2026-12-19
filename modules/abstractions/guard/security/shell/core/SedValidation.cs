namespace JoinCode.Abstractions.Security.Shell;

/// <summary>sed 安全验证详细结果 — 带命名步骤 stage、reasonCode 与已执行步骤轨迹。</summary>
public sealed record SedValidationDecision(bool IsSafe, string Stage, string? ReasonCode, IReadOnlyList<string> RuleTrace);

/// <summary>
/// sed 命令安全验证 — 深度对齐 TS sedValidation.ts
/// 双层防御: 允许列表(Allowlist) + 拒绝列表(Denylist)
/// 防止 w/W(写文件) 和 e/E(执行命令) 危险操作
/// </summary>
public static partial class SedValidation {
    /// <summary>
    /// 检查 sed 命令是否被允许列表通过 — 对齐 TS sedCommandIsAllowedByAllowlist
    /// 两种安全模式: 行打印命令(sed -n 'Np') 和 替换命令(sed 's/old/new/flags')
    /// </summary>
    public static bool IsAllowedByAllowlist(string command, bool allowFileWrites = false) {
        if (string.IsNullOrWhiteSpace(command)) {
            return false;
        }
        if (!SedValidationRules.Default.IsAvailable) return false;

        var trimmed = command.Trim();

        // 提取 sed 表达式
        var extraction = ExtractSedExpressions(trimmed);
        if (!extraction.Success) {
            return false;
        }

        // 检查是否有文件参数
        var hasFileArgs = HasFileArgs(trimmed, extraction);

        // 模式 1: 行打印命令 — 对齐 TS isLinePrintingCommand
        if (IsLinePrintingCommand(trimmed, extraction)) {
            return true;
        }

        // 模式 2: 替换命令 — 对齐 TS isSubstitutionCommand
        if (IsSubstitutionCommand(trimmed, extraction, hasFileArgs, allowFileWrites)) {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 检查 sed 命令是否包含危险操作 — 对齐 TS containsDangerousOperations
    /// 纵深防御: 即使通过允许列表，仍执行拒绝列表检查
    /// </summary>
    public static bool ContainsDangerousOperations(string command) {
        if (string.IsNullOrWhiteSpace(command)) {
            return true; // 无法验证则视为危险
        }
        var rules = SedValidationRules.Default;
        if (!rules.IsAvailable) return true;

        var trimmed = command.Trim();

        // 1. 非 ASCII 字符 — 防止 Unicode 同形字攻击
        if (ContainsNonAscii(trimmed)) {
            return true;
        }

        // 2. 危险字符（花括号/否定/步进地址等）— 由 sed_validation.yml 声明
        foreach (var ch in rules.DangerousChars) {
            if (trimmed.Contains(ch, StringComparison.Ordinal)) return true;
        }

        // 3. 换行符 — 多行命令太复杂
        if (trimmed.Contains('\n') || trimmed.Contains('\r')) {
            return true;
        }

        // 4. 注释 — 除非紧跟在 s 后面（作为分隔符）
        if (trimmed.Contains('#')) {
            // 检查 # 是否是 s 命令的分隔符 (s#old#new#)
            var hashIdx = trimmed.IndexOf('#');
            if (hashIdx <= 0 || trimmed[hashIdx - 1] != 's') {
                return true;
            }
        }

                if (ContainsBackslashTrick(trimmed)) {
            return true;
        }

        // 8. 提取表达式并检查危险模式
        return HasDangerousSedExpression(trimmed);
    }

    private static bool ContainsBackslashTrick(string trimmed) {
        var backslashIdx = trimmed.IndexOf('\\');
        while (backslashIdx >= 0) {
            if (backslashIdx + 1 < trimmed.Length) {
                var nextChar = trimmed[backslashIdx + 1];
                // s\ 作为反斜杠分隔符
                if (backslashIdx > 0 && trimmed[backslashIdx - 1] == 's') {
                    return true;
                }
                var altDelimiters = SedValidationRules.Default.BackslashAltDelimiters;
                // \X 替代分隔符
                if (altDelimiters.Contains(nextChar.ToString())) {
                    return true;
                }
            }
            backslashIdx = trimmed.IndexOf('\\', backslashIdx + 1);
        }
        return false;
    }

    private static bool HasDangerousSedExpression(string trimmed) {
        var extraction = ExtractSedExpressions(trimmed);
        if (!extraction.Success) {
            return true;
        }

        foreach (var expr in extraction.Expressions) {
            if (ExpressionContainsDangerousOps(expr)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检查 sed 命令约束 — 对齐 TS checkSedConstraints
    /// 返回 true 表示安全，false 表示需要用户确认
    /// </summary>
    public static bool IsSedCommandSafe(string command, bool allowFileWrites = false) {
        return ValidateDetailed(command, allowFileWrites).IsSafe;
    }

    /// <summary>校验 sed 命令并返回命名步骤、reasonCode 与规则轨迹（缺表 fail-closed）。</summary>
    public static SedValidationDecision ValidateDetailed(string command, bool allowFileWrites = false) {
        var trace = new List<string>();
        trace.Add("non-empty");
        if (string.IsNullOrWhiteSpace(command)) return new(false, "non-empty", "empty-command", trace);
        trace.Add("allowed-command");
        var rules = SedValidationRules.Default;
        if (!rules.IsAvailable) return new(false, "allowed-command", "rules-unavailable", trace);
        var firstToken = command.TrimStart().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
        if (!rules.AllowedCommands.Contains(firstToken)) return new(false, "allowed-command", "command-not-allowed", trace);
        trace.Add("allowlist");
        if (!IsAllowedByAllowlist(command, allowFileWrites)) return new(false, "allowlist", "allowlist-rejected", trace);
        trace.Add("dangerous-ops");
        if (ContainsDangerousOperations(command)) return new(false, "dangerous-ops", "dangerous-operations", trace);
        trace.Add("safe");
        return new(true, "safe", null, trace);
    }


    /// <summary>
    /// sed 表达式提取结果
    /// </summary>
    internal sealed class SedExtractionResult {
        /// <summary>获取是否解析成功。</summary>
        public bool Success { get; init; }
        /// <summary>获取 sed 表达式列表。</summary>
        public List<string> Expressions { get; init; } = [];
        /// <summary>获取文件参数列表。</summary>
        public List<string> FileArgs { get; init; } = [];
        /// <summary>获取是否启用就地编辑。</summary>
        public bool HasInPlace { get; init; }
    }

    /// <summary>
    /// 从 sed 命令中提取表达式 — 对齐 TS extractSedExpressions
    /// </summary>
    internal static SedExtractionResult ExtractSedExpressions(string command) {
        var tokens = SplitSedTokens(command);
        if (tokens.Count == 0) return new SedExtractionResult();
        if (!SedValidationRules.Default.AllowedCommands.Contains(tokens[0])) return new SedExtractionResult();
        var expressions = new List<string>();
        var fileArgs = new List<string>();
        var hasInPlace = false;
        var i = 1;
        while (i < tokens.Count) {
            var token = tokens[i];
            if (TryConsumeSedValueFlag(tokens, ref i, expressions, fileArgs, ref hasInPlace, out var error)) {
                if (error is not null) return error;
                continue;
            }
            if (TryConsumeSedInlineOrShortFlag(tokens, ref i, expressions, ref hasInPlace, out error)) {
                if (error is not null) return error;
                continue;
            }
            if (expressions.Count == 0) expressions.Add(token);
            else fileArgs.Add(token);
            i++;
        }
        return new SedExtractionResult { Success = true, Expressions = expressions, FileArgs = fileArgs, HasInPlace = hasInPlace };
    }

    private static bool TryConsumeSedValueFlag(List<string> tokens, ref int i, List<string> expressions, List<string> fileArgs, ref bool hasInPlace, out SedExtractionResult? error) {
        error = null;
        var token = tokens[i];
        if (token == "--") {
            i++;
            while (i < tokens.Count) { fileArgs.Add(tokens[i]); i++; }
            i = tokens.Count;
            return true;
        }
        if (token is "-e" or "--expression") {
            i++;
            if (i >= tokens.Count) { error = new SedExtractionResult(); return true; }
            expressions.Add(tokens[i]);
            i++;
            return true;
        }
        if (token.StartsWith("--expression=", StringComparison.Ordinal)) { expressions.Add(token["--expression=".Length..]); i++; return true; }
        if (token.StartsWith("-e=", StringComparison.Ordinal)) { expressions.Add(token["-e=".Length..]); i++; return true; }
        if (token is "-f" or "--file") { i += 2; return true; }
        if (token.StartsWith("--file=", StringComparison.Ordinal)) { i++; return true; }
        return false;
    }

    private static bool TryConsumeSedInlineOrShortFlag(List<string> tokens, ref int i, List<string> expressions, ref bool hasInPlace, out SedExtractionResult? error) {
        error = null;
        var token = tokens[i];
        if (token is "-i" or "--in-place") {
            hasInPlace = true;
            if (i + 1 < tokens.Count && !tokens[i + 1].StartsWith('-') &&
                (tokens[i + 1].StartsWith('.') || char.IsLetter(tokens[i + 1][0]))) i++;
            i++;
            return true;
        }
        if (token.StartsWith("--in-place=", StringComparison.Ordinal)) { hasInPlace = true; i++; return true; }
        if (token.Length > 1 && token.StartsWith('-') && !token.StartsWith("--")) {
            if (ContainsDangerousFlagCombo(token)) { error = new SedExtractionResult(); return true; }
            var eIdx = token.IndexOf('e');
            if (eIdx > 0 && token.Length > eIdx + 1) expressions.Add(token[(eIdx + 1)..]);
            i++;
            return true;
        }
        return false;
    }
}
