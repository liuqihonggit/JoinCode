namespace JoinCode.CliCommands;

/// <summary>
/// 固定输出契约 — 少数子命令只产出一种格式，不随 <c>--json</c>/<c>--format</c> 切换。
/// <para>在此之前这些选项被静默丢弃：脚本以为拿到 JSON，实际拿到人类可读文本（或反过来），
/// 直到下游解析失败才暴露。这里给一句明确提示，退出码不变 —— 命令本身执行成功，
/// 只是用户显式表达的格式诉求没有被满足（ADR 0201：显式输入不能被静默忽略）。</para>
/// <para>只检查子命令之前的前置参数：命令之后的 <c>--json</c> 可能属于子命令自己的参数
/// （如 <c>jcc tool call &lt;tool&gt; --json</c>），不能替它下结论。</para>
/// </summary>
internal static class FixedOutputContract {

    /// <summary>命令 → 固定格式说明；未列出的命令按 <c>--json</c>/<c>--format</c> 正常切换。</summary>
    private static readonly Dictionary<string, (bool Structured, string Note)> s_contracts = new(StringComparer.Ordinal) {
        ["tool"] = (false, "tool 固定输出文本（供人和 agent 直接阅读）"),
        ["experience"] = (false, "experience 固定输出文本（经验库诊断信息）"),
        ["slash_call"] = (false, "slash_call 固定输出文本（斜杠命令的原始输出）"),
        ["schema"] = (true, "schema 固定输出 JSON（供程序读取参数定义）"),
    };

    /// <summary>
    /// 判断用户显式要求的输出格式是否会被该命令忽略，并给出提示文案。
    /// </summary>
    /// <param name="command">子命令字面量（如 <c>tool</c>）。</param>
    /// <param name="globalArgs">子命令之前的前置参数。</param>
    /// <returns>需要提示时返回文案；无需提示返回 <see langword="null"/>。</returns>
    public static string? DescribeIgnoredMode(string command, string[] globalArgs) {
        if (!s_contracts.TryGetValue(command, out var contract))
            return null;

        if (contract.Structured) {
            // 固定 JSON 的命令：只有显式要 text 才算冲突（要 json 正好是默认行为）。
            if (!HasFormatValue(globalArgs, "text"))
                return null;
            return $"{contract.Note}，--format text 对它不生效；需要人读可把输出交给 jq 或 ConvertFrom-Json。";
        }

        var wantsStructured = Array.IndexOf(globalArgs, "--json") >= 0
            || HasFormatValue(globalArgs, "json", "ndjson", "stream-json");
        if (!wantsStructured)
            return null;
        return $"{contract.Note}，--json/--format 对它不生效；脚本请按文本解析，或去掉该选项以免误解。";
    }

    /// <summary>检测前置参数里是否存在 <c>--format</c>/<c>--output-format</c> 并取指定值。</summary>
    private static bool HasFormatValue(string[] args, params string[] values) {
        for (var i = 0; i < args.Length - 1; i++) {
            if (args[i] is not ("--format" or "--output-format"))
                continue;
            var value = args[i + 1];
            foreach (var candidate in values) {
                if (string.Equals(value, candidate, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }
}
