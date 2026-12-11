namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 工具名解析与推荐 — 从 ToolCallRepairService 提取的单一职责小类
/// <para>职责: 工具名归一化(大小写/下划线模糊匹配) + 相似工具名推荐(Levenshtein编辑距离)</para>
/// </summary>
internal static class ToolNameResolver {
    private static readonly Func<string, string?>[] ToolNameResolvers =
    [
        name => FileToolNameExtensions.FromValue(name)?.ToValue(),
        name => SearchToolNameExtensions.FromValue(name)?.ToValue(),
        name => WebToolNameExtensions.FromValue(name)?.ToValue(),
        name => ShellToolNameExtensions.FromValue(name)?.ToValue(),
        name => TaskToolNameExtensions.FromValue(name)?.ToValue(),
        name => TodoToolNameExtensions.FromValue(name)?.ToValue(),
        name => CodeToolNameExtensions.FromValue(name)?.ToValue(),
        name => GitToolNameExtensions.FromValue(name)?.ToValue(),
        name => NotebookToolNameExtensions.FromValue(name)?.ToValue(),
        name => MemoryToolNameExtensions.FromValue(name)?.ToValue(),
        name => PlanToolNameExtensions.FromValue(name)?.ToValue(),
        name => SkillToolNameExtensions.FromValue(name)?.ToValue(),
        name => McpToolNameExtensions.FromValue(name)?.ToValue(),
        name => CronToolNameExtensions.FromValue(name)?.ToValue(),
        name => SystemToolNameExtensions.FromValue(name)?.ToValue(),
        name => UserInteractionToolNameExtensions.FromValue(name)?.ToValue(),
        name => AuthToolNameExtensions.FromValue(name)?.ToValue(),
        name => ConfigToolNameExtensions.FromValue(name)?.ToValue(),
        name => PermissionToolNameExtensions.FromValue(name)?.ToValue(),
        name => AnalyticsToolNameExtensions.FromValue(name)?.ToValue(),
        name => PolicyToolNameExtensions.FromValue(name)?.ToValue(),
        name => AgentToolNameExtensions.FromValue(name)?.ToValue(),
        name => TeamToolNameExtensions.FromValue(name)?.ToValue(),
        name => WorkflowToolNameExtensions.FromValue(name)?.ToValue(),
        name => WorktreeToolNameExtensions.FromValue(name)?.ToValue(),
    ];

    /// <summary>
    /// 工具名归一化 — 将 LLM 返回的任意大小写工具名（如 read/READ/Read）归一化为标准名
    /// 利用各工具名枚举的 FromValue（OrdinalIgnoreCase）反查，找到标准名后返回
    /// 找不到匹配则返回原名（可能是 MCP 工具或自定义工具）
    /// </summary>
    public static string RepairToolName(string? toolName) {
        if (string.IsNullOrEmpty(toolName))
            return toolName ?? string.Empty;

        foreach (var resolver in ToolNameResolvers) {
            var standard = resolver(toolName);
            if (standard is not null)
                return standard;
        }

        // Fallback: 去下划线模糊匹配(WEBFETCH → web_fetch, DIRECTORYLIST → directory_list)
        return UnderscoreFallback(toolName) ?? toolName;
    }

    /// <summary>
    /// 去下划线模糊匹配 — 当 FromValue 精确匹配失败时,去掉下划线后 OrdinalIgnoreCase 比较
    /// <para>场景: WEBFETCH → web_fetch, webfetch → web_fetch</para>
    /// </summary>
    private static string? UnderscoreFallback(string name) {
        var normalized = name.Replace("_", "");
        return UnderscoreFallbackCore<FileToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<SearchToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<WebToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<ShellToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<TaskToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<TodoToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<CodeToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<GitToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<NotebookToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<MemoryToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<PlanToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<SkillToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<McpToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<CronToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<SystemToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<UserInteractionToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<AuthToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<ConfigToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<PermissionToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<AnalyticsToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<PolicyToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<AgentToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<TeamToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<WorkflowToolName>(normalized, v => v.ToValue())
            ?? UnderscoreFallbackCore<WorktreeToolName>(normalized, v => v.ToValue());
    }

    private static string? UnderscoreFallbackCore<TEnum>(string normalized, Func<TEnum, string> toValue) where TEnum : struct, Enum {
        foreach (var value in Enum.GetValues<TEnum>()) {
            var enumValue = toValue(value);
            if (enumValue.Replace("_", "").Equals(normalized, StringComparison.OrdinalIgnoreCase))
                return enumValue;
        }
        return null;
    }

    /// <summary>
    /// 工具名模糊匹配 — 当用户/AI 调用不存在的工具名时,推荐相似工具名
    /// <para>匹配策略: 精确(大小写不同) > 前缀 > 子串 > 编辑距离≤3 且不超过名字长度一半</para>
    /// <para>返回按相似度降序排列的工具名,最多 5 个</para>
    /// </summary>
    public static IReadOnlyList<string> SuggestToolNames(string input, IEnumerable<string> availableTools) {
        if (string.IsNullOrEmpty(input) || availableTools is null)
            return Array.Empty<string>();

        var scored = new List<(string Name, int Score)>();
        foreach (var tool in availableTools) {
            var score = ComputeNameSimilarity(input, tool);
            if (score > 0)
                scored.Add((tool, score));
        }

        return FilterWeakMatches(scored)
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .Take(5)
            .Select(s => s.Name)
            .ToList();
    }

    /// <summary>
    /// 过滤弱相关的子串命中：存在明确前缀/精确匹配时，低于最高分 15 分的候选只会稀释建议。
    /// </summary>
    private static List<(string Name, int Score)> FilterWeakMatches(List<(string Name, int Score)> scored) {
        if (scored.Count == 0) return scored;
        var top = scored.Max(static s => s.Score);
        var threshold = top - 15;
        return scored.Where(s => s.Score >= threshold).ToList();
    }

    private static int ComputeNameSimilarity(string input, string candidate) {
        if (string.Equals(input, candidate, StringComparison.OrdinalIgnoreCase))
            return 100;

        if (input.Length > candidate.Length && input.StartsWith(candidate, StringComparison.OrdinalIgnoreCase))
            return 80 - (input.Length - candidate.Length);

        if (input.Length < candidate.Length && candidate.StartsWith(input, StringComparison.OrdinalIgnoreCase))
            return 60 - (candidate.Length - input.Length);

        if (input.Contains(candidate, StringComparison.OrdinalIgnoreCase) || candidate.Contains(input, StringComparison.OrdinalIgnoreCase))
            return 40;

        var dist = LevenshteinIgnoreCase(input, candidate);
        // 距离 1–2 的拼写错误直接收；距离 3 只在名字足够长（改动严格小于一半）时才算建议，
        // 否则 echo→edit 这种换掉大半名字的候选会误导用户。
        // 用「严格小于」：bogus→logout 正好 3/6，改掉了半个词，用户看到只会困惑。
        if (dist > 3)
            return 0;
        // 极短输入（≤3 字符）的距离 2 只接受「同一组字母换序」：gti→git 是手滑，
        // zg→tag 这种换了两个字符的匹配只是噪声。
        if (dist == 2 && input.Length <= 3 && !IsSameLetters(input, candidate))
            return 0;
        if (dist < 3 || dist * 2 < Math.Max(input.Length, candidate.Length))
            return 30 - dist;

        return 0;
    }

    /// <summary>两个名字是否只是字母顺序不同（忽略大小写）— 用于区分「手滑换序」与「另一个词」。</summary>
    private static bool IsSameLetters(string a, string b) {
        if (a.Length != b.Length) return false;
        var counts = new Dictionary<char, int>(a.Length);
        foreach (var c in a) {
            var key = char.ToLowerInvariant(c);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        foreach (var c in b) {
            var key = char.ToLowerInvariant(c);
            if (!counts.TryGetValue(key, out var left) || left == 0)
                return false;
            counts[key] = left - 1;
        }
        return true;
    }

    /// <summary>
    /// Levenshtein 编辑距离(大小写不敏感)
    /// </summary>
    private static int LevenshteinIgnoreCase(string a, string b) {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;

        for (var i = 1; i <= a.Length; i++) {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++) {
                var cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                curr[j] = Math.Min(Math.Min(prev[j] + 1, curr[j - 1] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[b.Length];
    }
}