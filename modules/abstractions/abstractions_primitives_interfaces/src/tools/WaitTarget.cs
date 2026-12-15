namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 后台等待对象提取（DSG058）— 把一次工具调用或一条命令归一成"在等什么"：
/// 人读的 <c>Subject</c>（如 <c>等 CI PR#738</c>）与机读的 <c>WaitKey</c>（同一目标的多路等待共享同一个键）。
/// <para>
/// 为什么需要它：托管任务快照只有工具名，两个 <c>gh_pr_wait</c>（PR #738 / #740）在摘要里会退化成
/// 两行完全相同的文本，模型只能靠时长猜"哪个是哪个"。目标身份必须从调用参数/命令里提取，
/// 并且只在进程内使用 —— 不落库、不进 transcript（DSG058 I1）。
/// </para>
/// <para>
/// 提取失败一律返回 <c>null</c> 键：调用方据此让该条目不参与跨来源分组，
/// 宁可多一行，也不要把两个不同目标错误合并。
/// </para>
/// </summary>
public static partial class WaitTarget {
    /// <summary>目标主题的最大展示长度 — 一行一条，超出从尾部截断。</summary>
    public static readonly int MaxSubjectChars = FeatureFlagCatalog.GetInt("WaitTarget.MaxSubjectChars"); // yaml默认 40

    /// <summary>github 等待类命令的 PR 编号（<c>gh pr checks 738 --watch</c> / <c>gh pr wait 738</c>）。</summary>
    [GeneratedRegex(@"gh\s+pr\s+(?:checks|wait)\s+#?(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrWaitCommand();

    /// <summary>github 等待类命令的 Run 编号（<c>gh run wait 123</c>）。</summary>
    [GeneratedRegex(@"gh\s+run\s+wait\s+#?(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RunWaitCommand();

    /// <summary>睡眠命令（sleep 90 / Start-Sleep -Seconds 90 / powershell -c "Start-Sleep -Seconds 90"）。</summary>
    [GeneratedRegex(@"\b(?:sleep|start-sleep)\b(?:\s+-seconds)?\s+(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SleepCommand();

    /// <summary>
    /// 从工具调用提取目标 — 参数只读取身份白名单键，不整段回显参数 JSON（避免把密钥/长文本带进提示）。
    /// </summary>
    /// <param name="toolName">工具名（如 <c>gh_pr_wait</c> / <c>bash</c>）。</param>
    /// <param name="arguments">工具参数。</param>
    /// <returns>主题与目标键；目标键为 null 表示提取失败（调用方不得据此跨来源分组）。</returns>
    public static (string Subject, string? WaitKey) FromToolCall(
        string toolName, IReadOnlyDictionary<string, JsonElement>? arguments) {
        var name = toolName?.Trim() ?? string.Empty;
        var lower = name.ToLowerInvariant();
        var args = arguments ?? new Dictionary<string, JsonElement>();

        if (IsShellTool(lower)) {
            var command = FirstString(args, "command", "cmd", "script");
            return string.IsNullOrWhiteSpace(command)
                ? (name, null)
                : FromCommand(command);
        }

        if (lower.Contains("gh_", StringComparison.Ordinal) || lower.StartsWith("github", StringComparison.Ordinal)) {
            var repo = FirstString(args, "repo", "repository");
            var pr = FirstString(args, "pr_number", "pr", "number", "pull_request");
            var run = FirstString(args, "run_id", "run");
            var branch = FirstString(args, "branch", "head");
            var wait = lower.Contains("wait", StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(pr)) {
                var subject = wait ? $"等 CI PR#{pr}" : $"PR#{pr}";
                return (subject, $"{lower}:{repo ?? "-"}#{pr}");
            }
            if (!string.IsNullOrWhiteSpace(run)) {
                var subject = wait ? $"等 Run {run}" : $"Run {run}";
                return (subject, $"{lower}:run/{run}");
            }
            if (!string.IsNullOrWhiteSpace(branch))
                return ($"分支 {branch}", $"{lower}:branch/{branch}");
            if (!string.IsNullOrWhiteSpace(repo))
                return ($"仓库 {repo}", $"{lower}:repo/{repo}");
        }

        var path = FirstString(args, "path", "file_path", "file");
        if (!string.IsNullOrWhiteSpace(path))
            return ($"文件 {Leaf(path)}", $"file:{NormalizePath(path)}");

        var description = FirstString(args, "description", "task", "prompt");
        if (!string.IsNullOrWhiteSpace(description))
            return (TruncateTail(description), $"{lower}:{TruncateTail(description)}");

        return (name, null);
    }

    /// <summary>
    /// 从命令行提取目标 — 先匹配等待类命令（PR/Run/睡眠），否则回退到命令尾部。
    /// </summary>
    /// <param name="command">完整命令行。</param>
    /// <param name="workingDirectory">工作目录（参与目标键，避免两个仓库的同名命令被合并）。</param>
    /// <returns>主题与目标键；目标键为 null 表示提取失败。</returns>
    public static (string Subject, string? WaitKey) FromCommand(string command, string? workingDirectory = null) {
        if (string.IsNullOrWhiteSpace(command))
            return ("命令", null);

        var normalized = NormalizeWhitespace(command);
        var key = $"shell:{NormalizePath(workingDirectory ?? string.Empty)}|{normalized}";

        if (PrWaitCommand().Match(normalized) is { Success: true } pr)
            return ($"等 CI PR#{pr.Groups[1].Value}", key);
        if (RunWaitCommand().Match(normalized) is { Success: true } run)
            return ($"等 Run {run.Groups[1].Value}", key);
        if (SleepCommand().Match(normalized) is { Success: true } sleep)
            return ($"等 {sleep.Groups[1].Value}s", key);

        return (TruncateTail(normalized), key);
    }

    /// <summary>尾部截断 — 命令的区分信息通常在末尾（路径、PR 号、目标名），从前缀切会恰好切掉身份。</summary>
    /// <param name="text">原文。</param>
    /// <param name="maxChars">最大长度。</param>
    /// <returns>可读的单行主题。</returns>
    public static string TruncateTail(string? text, int? maxChars = null) {
        var limit = maxChars ?? MaxSubjectChars;
        var normalized = NormalizeWhitespace(text);
        if (normalized.Length <= limit)
            return normalized;
        var keep = Math.Max(1, limit - 1);
        return string.Concat("…", normalized.AsSpan(normalized.Length - keep));
    }

    /// <summary>折叠空白 — 命令行里的换行/多空格会让一条摘要撑成多行。</summary>
    /// <param name="text">原文。</param>
    /// <returns>单行文本。</returns>
    private static string NormalizeWhitespace(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : Regex.Replace(text.ReplaceLineEndings(" "), @"\s+", " ").Trim();

    /// <summary>路径归一 — 统一分隔符并去掉尾部斜杠，供目标键比较。</summary>
    /// <param name="path">原始路径。</param>
    /// <returns>归一后的路径。</returns>
    private static string NormalizePath(string path) =>
        string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : path.Trim().Replace('\\', '/').TrimEnd('/');

    /// <summary>取路径末段 — 摘要里显示文件名比显示完整路径更有辨识度。</summary>
    /// <param name="path">路径。</param>
    /// <returns>末段名称。</returns>
    private static string Leaf(string path) {
        var normalized = NormalizePath(path);
        var index = normalized.LastIndexOf('/');
        return index >= 0 && index + 1 < normalized.Length ? normalized[(index + 1)..] : normalized;
    }

    /// <summary>按候选键取第一个非空字符串参数（数字按原始文本返回）。</summary>
    private static string? FirstString(IReadOnlyDictionary<string, JsonElement> args, params string[] names) {
        foreach (var name in names) {
            if (!args.TryGetValue(name, out var value))
                continue;
            var text = value.ValueKind switch {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }
        return null;
    }

    /// <summary>是否为 shell 类工具（命令本身即目标来源）。</summary>
    private static bool IsShellTool(string lowerName) =>
        lowerName is "bash" or "powershell" or "powershell_script" or "shell" or "shell_bash" or "run_command";
}
