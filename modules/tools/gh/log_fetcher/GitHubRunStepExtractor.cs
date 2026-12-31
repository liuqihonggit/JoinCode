namespace McpToolDispatch;

/// <summary>
/// GitHub Run 步骤名提取与日志累积工具 — 从日志行/zip entry 名提取步骤名,累积日志到摘要
/// </summary>
internal static class GitHubRunStepExtractor {
    /// <summary>
    /// 从日志行提取步骤名 — REST API 格式 [entry.Name] line 优先,回退 gh CLI TSV 格式
    /// </summary>
    public static string? TryExtractStepName(string line) {
        // REST API 格式: [entry.Name] logLine — entry.Name 是 zip 文件名(如 0_Checkout.txt)
        if (line.StartsWith('[')) {
            var closeIdx = line.IndexOf(']');
            if (closeIdx > 1) {
                return ExtractStepNameFromEntryName(line[1..closeIdx]);
            }
        }

        // gh CLI TSV 格式: 列1\t步骤名\t...
        var tabIdx = line.IndexOf('\t');
        if (tabIdx < 0) return null;
        var secondTabIdx = line.IndexOf('\t', tabIdx + 1);
        return secondTabIdx > tabIdx ? line[(tabIdx + 1)..secondTabIdx] : line[(tabIdx + 1)..];
    }

    /// <summary>
    /// 从 zip entry 名提取步骤名 — "0_Checkout.txt" → "Checkout", "Build.txt" → "Build", "0_build/1_Test.txt" → "Test"
    /// </summary>
    public static string ExtractStepNameFromEntryName(string entryName) {
        var name = entryName;
        var slashIdx = name.LastIndexOf('/');
        if (slashIdx >= 0) name = name[(slashIdx + 1)..];
        var dotIdx = name.LastIndexOf('.');
        if (dotIdx > 0) name = name[..dotIdx];
        var underscoreIdx = name.IndexOf('_');
        if (underscoreIdx > 0 && int.TryParse(name.AsSpan(0, underscoreIdx), out _))
            name = name[(underscoreIdx + 1)..];
        return name.Length == 0 ? entryName : name;
    }

    /// <summary>
    /// 模糊匹配步骤名 — 精确匹配由调用方 TryGetValue 处理,这里只处理归一化匹配
    /// <para>支持 dotnet_build 匹配 dotnet build,ci-build 匹配 ci build 等(下划线/连字符/空格等价)</para>
    /// <para>还支持子串包含匹配: 传 "build" 可匹配 "dotnet build"(唯一命中时)</para>
    /// </summary>
    public static string? TryFuzzyMatchStepName(IEnumerable<string> keys, string query) {
        var normalizedQuery = NormalizeStepName(query);
        string? containsMatch = null;
        var containsCount = 0;
        foreach (var key in keys) {
            var normalizedKey = NormalizeStepName(key);
            if (string.Equals(normalizedKey, normalizedQuery, StringComparison.OrdinalIgnoreCase))
                return key;
            if (normalizedKey.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)) {
                containsCount++;
                containsMatch = key;
            }
        }
        return containsCount == 1 ? containsMatch : null;
    }

    private static string NormalizeStepName(string name) => name.Replace('_', ' ').Replace('-', ' ').Trim();

    /// <summary>
    /// 累积一行日志到 summary 和 sectionContents — 用指定 stepName
    /// </summary>
    public static void Accumulate(string line, int lineNumber, string stepName, RunLogSummary summary, Dictionary<string, Dictionary<string, List<string>>> sectionContents) {
        string? ansiBuffer = null;
        Accumulate(GitHubRunLogText.StripLogTimestamp(line.AsSpan(), ref ansiBuffer), lineNumber, stepName, summary, sectionContents);
    }

    /// <summary>
    /// 累积一行日志到 summary 和 sectionContents — 输入为已去时间戳前缀的切片(未去 ANSI)
    /// </summary>
    public static void Accumulate(ReadOnlySpan<char> content, int lineNumber, string stepName, RunLogSummary summary, Dictionary<string, Dictionary<string, List<string>>> sectionContents) {
        var sectionType = CiLogAnalyzer.ParseSectionType(content);

        ref var stepLineCount = ref CollectionsMarshal.GetValueRefOrAddDefault(summary.StepLineCounts, stepName, out _);
        stepLineCount++;

        // 记录步骤行号范围(结构化定位: 正则可按步骤范围缩小搜索)
        ref var lineRange = ref CollectionsMarshal.GetValueRefOrAddDefault(summary.StepLineRanges, stepName, out var hasRange);
        lineRange = hasRange ? (lineRange.Start, lineNumber) : (lineNumber, lineNumber);

        ref var secCounts = ref CollectionsMarshal.GetValueRefOrAddDefault(summary.SectionCounts, stepName, out var hasSecCounts);
        if (!hasSecCounts || secCounts is null)
            secCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        ref var secCount = ref CollectionsMarshal.GetValueRefOrAddDefault(secCounts, sectionType, out _);
        secCount++;

        ref var stepSecs = ref CollectionsMarshal.GetValueRefOrAddDefault(sectionContents, stepName, out var hasStepSecs);
        if (!hasStepSecs || stepSecs is null)
            stepSecs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        ref var secLines = ref CollectionsMarshal.GetValueRefOrAddDefault(stepSecs, sectionType, out var hasSecLines);
        if (!hasSecLines || secLines is null)
            secLines = new List<string>();
        secLines.Add(GitHubRunLogText.StripAnsiEscapes(content));
    }
}