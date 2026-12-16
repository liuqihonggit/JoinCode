namespace JoinCode.Abstractions.Security.Shell;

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

        var trimmed = command.Trim();

        // 1. 非 ASCII 字符 — 防止 Unicode 同形字攻击
        if (ContainsNonAscii(trimmed)) {
            return true;
        }

        // 2. 花括号 — 块结构太复杂无法安全解析
        if (trimmed.Contains('{') || trimmed.Contains('}')) {
            return true;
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

        // 5. 否定操作符 — 在行首或地址后的 !
        if (trimmed.Contains('!')) {
            return true;
        }

        // 6. GNU 步进地址 ~ (N~M 格式)
        if (trimmed.Contains('~')) {
            return true;
        }

        // 7. 反斜杠技巧 — s\ 作为分隔符或 \X 替代分隔符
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
                // \X 替代分隔符 (|, #, %, @ 等)
                if (nextChar is '|' or '#' or '%' or '@' or '!' or '^' or '&' or '*' or '+' or '?' or ':' or ',' or ';' or '=') {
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
        if (string.IsNullOrWhiteSpace(command)) {
            return false;
        }

        // 双层防御: 先检查允许列表，再检查拒绝列表
        if (!IsAllowedByAllowlist(command, allowFileWrites)) {
            return false;
        }

        // 纵深防御: 即使通过允许列表，仍执行拒绝列表检查
        if (ContainsDangerousOperations(command)) {
            return false;
        }

        return true;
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
        if (tokens.Count == 0) {
            return new SedExtractionResult();
        }

        // 第一个 token 应该是 "sed"
        if (!tokens[0].Equals(PathCommand.Sed.ToValue(), StringComparison.OrdinalIgnoreCase)) {
            return new SedExtractionResult();
        }

        var expressions = new List<string>();
        var fileArgs = new List<string>();
        var hasInPlace = false;
        var i = 1; // 跳过 "sed"

        while (i < tokens.Count) {
            var token = tokens[i];

            // -- 定界符
            if (token == "--") {
                i++;
                // 剩余全是文件参数
                while (i < tokens.Count) {
                    fileArgs.Add(tokens[i]);
                    i++;
                }
                break;
            }

            // -e/--expression 标志
            if (token is "-e" or "--expression") {
                i++;
                if (i < tokens.Count) {
                    expressions.Add(tokens[i]);
                } else {
                    return new SedExtractionResult(); // 缺少参数
                }
                i++;
                continue;
            }

            // --expression=value 格式
            if (token.StartsWith("--expression=", StringComparison.Ordinal)) {
                expressions.Add(token["--expression=".Length..]);
                i++;
                continue;
            }

            // -e=value 格式 (非标准但某些实现支持)
            if (token.StartsWith("-e=", StringComparison.Ordinal)) {
                expressions.Add(token["-e=".Length..]);
                i++;
                continue;
            }

            // -f/--file 标志
            if (token is "-f" or "--file") {
                i += 2; // 跳过标志和文件路径
                continue;
            }

            // --file=value 格式
            if (token.StartsWith("--file=", StringComparison.Ordinal)) {
                i++;
                continue;
            }

            // -i/--in-place 标志
            if (token is "-i" or "--in-place") {
                hasInPlace = true;
                // -i 可选参数 (如 -i.bak): 检查后缀
                if (i + 1 < tokens.Count && !tokens[i + 1].StartsWith('-') &&
                    (tokens[i + 1].StartsWith('.') || char.IsLetter(tokens[i + 1][0]))) {
                    i++; // 跳过后缀
                }
                i++;
                continue;
            }

            // --in-place=value 格式
            if (token.StartsWith("--in-place=", StringComparison.Ordinal)) {
                hasInPlace = true;
                i++;
                continue;
            }

            // 其他短标志组合 (如 -nE, -nz)
            if (token.Length > 1 && token.StartsWith('-') && !token.StartsWith("--")) {
                // 检查危险标志组合: -ew, -eW, -ee, -we, -wE
                if (ContainsDangerousFlagCombo(token)) {
                    return new SedExtractionResult(); // 危险组合
                }

                // 检查 -e 融合 (如 -e's/old/new/g')
                var eIdx = token.IndexOf('e');
                if (eIdx > 0 && token.Length > eIdx + 1) {
                    // -e 后面直接跟表达式
                    expressions.Add(token[(eIdx + 1)..]);
                }

                i++;
                continue;
            }

            // 非标志参数 — 第一个是表达式，后续是文件参数
            if (expressions.Count == 0) {
                expressions.Add(token);
            } else {
                fileArgs.Add(token);
            }

            i++;
        }

        return new SedExtractionResult {
            Success = true,
            Expressions = expressions,
            FileArgs = fileArgs,
            HasInPlace = hasInPlace,
        };
    }
}
