namespace JoinCode.CliCommands;

/// <summary>
/// 扁平元动词子命令的公共支撑 — 位置参数/选项扫描/未知选项检测/输出格式判定。
/// <para>ADR: 0069 — 扁平元动词风格，位置参数为主，不经过 System.CommandLine 嵌套子命令。</para>
/// <para>
/// TASK100 S4：此处的 16 个 <c>case</c> 已删除 —— 命令分发改由节点表
/// （<see cref="CliCommandNodes"/>）驱动，本类只保留各子命令共用的解析工具。
/// </para>
/// </summary>
internal static class FlatSubCommandRouter {

    /// <summary>
    /// 只将第一个位置参数解释为入口级子命令。全局选项的值即使与命令同名，
    /// 也必须先被选项消费；未知选项和裸位置参数交给常规解析器报错或处理。
    /// </summary>
    internal static int? FindSubCommandIndex(string[] args) {
        for (var i = 0; i < args.Length; i++) {
            var token = args[i];
            if (CliArgCliOptionConstants.AllOptionNames.Contains(token)) {
                if (!CliArgCliOptionConstants.BooleanFlags.Contains(token) && i + 1 < args.Length)
                    i++;
                continue;
            }
            // 未知选项可能带值，不能猜它后面的命令名；让参数解析器给出原始错误。
            if (token.StartsWith('-'))
                return null;
            return CliSubCommandExtensions.FromValue(token) is not null ? i : null;
        }
        return null;
    }

    /// <summary>
    /// 解析成功后检查是否还有未被任何选项消费的裸位置参数 — 子命令已在入口路由，
    /// 这里剩下的裸值没有合法语义（如 `jcc hello`、`-p hi extra`）。静默忽略会让用户
    /// 以为输入已生效，实际却进入 TUI 或丢掉附加参数，因此必须在主流程前明确失败。
    /// </summary>
    internal static string? FindUnexpectedPositional(string[] args) {
        for (var i = 0; i < args.Length; i++) {
            var token = args[i];
            if (CliArgCliOptionConstants.AllOptionNames.Contains(token)) {
                if (!CliArgCliOptionConstants.BooleanFlags.Contains(token) && i + 1 < args.Length)
                    i++;
                continue;
            }
            if (token.StartsWith('-'))
                continue;
            return token;
        }
        return null;
    }

    internal static string? GetPositional(string[] args, int index) {
        var positionalIndex = 0;
        for (var i = 1; i < args.Length; i++) {
            if (args[i].StartsWith("--")) {
                if (ShouldConsumeNext(args, i))
                    i++;
                continue;
            }
            if (positionalIndex == index)
                return args[i];
            positionalIndex++;
        }
        return null;
    }

    /// <summary>
    /// 获取从指定索引开始的所有位置参数（跳过 --option 及其值）。
    /// </summary>
    internal static string[]? GetAllPositional(string[] args, int startIndex) {
        var result = new List<string>();
        var positionalIndex = 0;
        for (var i = 1; i < args.Length; i++) {
            if (args[i].StartsWith("--")) {
                if (ShouldConsumeNext(args, i))
                    i++;
                continue;
            }
            if (positionalIndex >= startIndex)
                result.Add(args[i]);
            positionalIndex++;
        }
        return result.Count > 0 ? result.ToArray() : null;
    }

    /// <summary>
    /// 判断 --option 是否应吞掉下一个 token 作为其值。
    /// 布尔标志（AcceptsValue=false）不吞值；key=value 形式的 token 永远不被吞（保护 MCP 工具参数）。
    /// 双保险：① 全局+子命令 BooleanFlags 白名单（源码生成器自动维护）② key=value 格式检测
    /// </summary>
    private static bool ShouldConsumeNext(string[] args, int i) {
        if (CliArgCliOptionConstants.BooleanFlags.Contains(args[i])
            || ToolCallArgCliOptionConstants.BooleanFlags.Contains(args[i]))
            return false;
        if (i + 1 >= args.Length)
            return false;
        if (args[i + 1].StartsWith("--"))
            return false;
        if (IsKeyValuePair(args[i + 1]))
            return false;
        return true;
    }

    /// <summary>
    /// 判断 token 是否为 key=value 形式（= 不在首位和末位）
    /// </summary>
    private static bool IsKeyValuePair(string token) {
        var eqIdx = token.IndexOf('=');
        return eqIdx > 0 && eqIdx < token.Length - 1;
    }

    /// <summary>
    /// 检测未知 --flag — 供各子命令内部调用，传入自己的合法选项集合（全局 + 子命令特有）。
    /// <para>全穿透架构：args[0] 为子命令名，从 args[1] 开始扫描。
    /// 未命中任何 allowedSets 的 --flag 返回 Rust 风格报错，不静默吞掉。</para>
    /// </summary>
    internal static string? DetectUnknownOptions(string[] args, params FrozenSet<string>[] allowedSets) {
        for (var i = 1; i < args.Length; i++) {
            if (!args[i].StartsWith("--"))
                continue;
            var matched = false;
            foreach (var set in allowedSets) {
                if (set.Contains(args[i])) {
                    matched = true;
                    break;
                }
            }
            if (matched)
                continue;
            return CliErrorCatalog.ArgUnknownOption(args[i]).ToRustStyleString(args, i);
        }
        return null;
    }

    internal static string? GetOptionValue(string[] args, string optionName) {
        for (var i = 1; i < args.Length - 1; i++) {
            if (args[i] == optionName)
                return args[i + 1];
        }
        return null;
    }

    internal static bool HasFlag(string[] args, string flagName)
        => Array.IndexOf(args, flagName) >= 0;

    /// <summary>
    /// 子命令用法/选项错误 — JSON 模式写 stdout 统一错误包，文本模式写 stderr。
    /// <para>子命令都声明了 `--json`，错误也必须是可解析的同一结构；否则脚本只能看到空 stdout。</para>
    /// </summary>
    internal static int WriteUsageError(string[] args, string message) {
        if (!ShouldOutputJson(args)) {
            TerminalHelper.WriteError(message);
            return 1;
        }
        // 文本模式用 Rust 风格多行诊断；结构化模式只保留首行结论，避免 message 里再嵌一段终端排版。
        var envelope = Cli.Output.CliOutputEnvelope.Fail(CliErrorCatalog.ArgParseError(ToStructuredMessage(message)));
        System.Console.WriteLine(envelope.ToString());
        return 1;
    }

    private static string ToStructuredMessage(string message) {
        var lineBreak = message.IndexOf('\n');
        if (lineBreak < 0)
            return message;
        var firstLine = message[..lineBreak].TrimEnd('\r');
        const string prefix = "error: ";
        return firstLine.StartsWith(prefix, StringComparison.Ordinal) ? firstLine[prefix.Length..] : firstLine;
    }

    /// <summary>
    /// 统一判断是否输出 JSON — 默认 JSON 输出,--format text 显式请求彩色文本。
    /// <para>ADR 0069 决策6 + 统一返回结构: 所有子命令默认输出 JSON(结构化),
    /// --format text 显式请求彩色文本,--json 保持作为别名(默认即 JSON)。</para>
    /// <para>全局默认: 环境变量 JCC_OUTPUT_FORMAT=text 时默认纯文本(降 AI token),显式 --format 优先</para>
    /// </summary>
    internal static bool ShouldOutputJson(string[] args) {
        var formatValue = GetOptionValue(args, CliArgCliOptionConstants.FormatLongName);
        if (!string.IsNullOrEmpty(formatValue))
            return !string.Equals(formatValue, "text", StringComparison.OrdinalIgnoreCase);
        var envFormat = Environment.GetEnvironmentVariable(JccEnvVar.OutputFormat.ToValue());
        if (string.Equals(envFormat, "text", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }
}