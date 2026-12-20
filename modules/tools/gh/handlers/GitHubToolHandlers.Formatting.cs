namespace McpToolDispatch;

public partial class GitHubToolHandlers {
    /// <summary>
    /// 统一三档输出格式化 — jq > json_fields > verbosity=2 完整JSON > verbosity=1 精简JSON > 默认 Summarizer
    /// <para>jq: 在完整 JSON body 上应用 SimpleJqEvaluator 筛选,优先级最高</para>
    /// <para>verbosity: 0=gh风格人类可读(默认) 1=精简JSON 2=完整JSON</para>
    /// <para>GAP-038-03: verbosity 为 null 时读 JCC_OUTPUT_FORMAT 环境变量作默认值(gh_style/read_offset/compact_json/full_json)</para>
    /// <para>截断: 超过 JCC_MAX_OUTPUT_CHARS(默认30000)字符时在换行符处截断,提示用 --skip_lines 续读</para>
    /// <para>偏移量: skip_lines/start_line 支持分页续读截断内容</para>
    /// <para>行号: gh_style/read_offset 模式为多行输出加行号(tab/箭头),复用 FileOperationConfig.CompactLinePrefix</para>
    /// <para>full_json: 完整JSON不截断不加行号,直接返回原始body</para>
    /// </summary>
    internal string FormatGhOutput(string body, int? verbosity, string? json_fields, Func<string, string> summarize, string? compactFields = null, string? jq = null, int? skipLines = null, int? startLine = null, string? toolName = null) {
        using var fallbackScope = GitHubToolFallback.BeginScope();
        // jq/json_fields 是显式过滤，优先级高于 full_json — 即使 verbosity=2 也先处理
        var filtered = ApplyExplicitFilters(body, jq, json_fields);
        if (filtered is not null)
            return fallbackScope.Complete(
                ApplyPaginationAndTruncation(filtered, skipLines, startLine, toolName, _compactLinePrefix, addLineNumbers: false));

        var effectiveVerbosity = verbosity ?? GetVerbosityFromEnv();
        if (effectiveVerbosity == 2) return fallbackScope.Complete(body);  // full_json: 无显式过滤时直接返回完整JSON

        var formatted = effectiveVerbosity == 1
            ? FilterJsonFields(body, compactFields ?? "id,number,title,state,name")
            : summarize(body);
        return fallbackScope.Complete(
            ApplyPaginationAndTruncation(formatted, skipLines, startLine, toolName, _compactLinePrefix, addLineNumbers: false));
    }

    /// <summary>应用显式过滤 — jq/json_fields 非空时返回过滤结果，均为空时返回 null 交回 verbosity 决策
    /// <para>当 json_fields 和 jq 同时存在时,先应用 json_fields 过滤再应用 jq（支持 --json headRefOid --jq '.headRefOid' 模式）</para>
    /// <para>jq 写错时抛 <see cref="JqSyntaxException"/>，不再静默回退整份 JSON —— 否则「漏写点号」这类错误
    /// 会被看成 jq 生效、只是字段很多（实测 <c>jcc gh api user --jq login</c>）。</para>
    /// </summary>
    private static string? ApplyExplicitFilters(string body, string? jq, string? json_fields) {
        if (!string.IsNullOrEmpty(json_fields)) {
            var filtered = FilterJsonFields(body, json_fields);
            return string.IsNullOrEmpty(jq) ? filtered : EvaluateJqOrThrow(filtered, jq);
        }
        return string.IsNullOrEmpty(jq) ? null : EvaluateJqOrThrow(body, jq);
    }

    /// <summary>求值 jq，失败抛出带原因的 <see cref="JqSyntaxException"/>。</summary>
    private static string EvaluateJqOrThrow(string json, string jq) {
        var result = SimpleJqEvaluator.TryEvaluate(json, jq, out var error);
        if (result is null) throw new JqSyntaxException($"jq 表达式无法执行: {jq}\n原因: {error}");
        return result;
    }

    /// <summary>对已构造好的 JSON 应用 --jq — 给"增强路径"用（字段过滤已做，只需 jq 后处理）。
    /// <para>pr view 的 statusCheckRollup/autoMergeRequest 走 GraphQL 模拟字段专用路径，
    /// 那段代码直接返回构造好的 JSON，绕过了 FormatGhOutput 的 jq 阶段 —— 表现为
    /// `--json autoMergeRequest --jq '.autoMergeRequest'` 返回整份对象而非筛选值。</para></summary>
    internal static string ApplyJqToJson(string json, string? jq)
        => string.IsNullOrEmpty(jq) ? json : EvaluateJqOrThrow(json, jq);

    /// <summary>
    /// 应用偏移量分页 + 换行符截断 + 行号 + 诱导续读提示
    /// <para>1. start_line/skip_lines 分页: 跳过前 N 行,显示后续内容</para>
    /// <para>2. 截断: 超过 JCC_MAX_OUTPUT_CHARS(默认30000)字符时在换行符处截断(不断半句),提示用 --skip_lines 续读</para>
    /// <para>3. 行号: addLineNumbers=true 时用 LineNumberFormatter 为每行加行号前缀(tab/箭头)</para>
    /// </summary>
    internal static string ApplyPaginationAndTruncation(string output, int? skipLines, int? startLine, string? toolName = null, bool compactLinePrefix = true, bool addLineNumbers = true) {
        var ctx = new LogContext {
            ToolName = toolName, SkipLines = skipLines, StartLine = startLine,
            PageSize = GetPageSize(), CharThreshold = GetMaxOutputChars(),
            AddLineNumbers = addLineNumbers, CompactLinePrefix = compactLinePrefix,
        };
        var pipeline = LogPipeline.CreateFormatPipeline();
        var lines = new List<string>();
        var iter = pipeline.RunAsync(ctx, SplitLinesAsync(output), default).GetAsyncEnumerator();
        try {
            while (iter.MoveNextAsync().GetAwaiter().GetResult())  // style-allow: sync-block — 同步迭代器契约: API 分页迭代在同步循环内推进
                lines.Add(iter.Current);
        } finally {
            iter.DisposeAsync().GetAwaiter().GetResult();  // style-allow: sync-block — 同步迭代器契约: API 分页迭代在同步循环内推进
        }
        return string.Join('\n', lines);
    }

    /// <summary>将字符串按行拆分为异步枚举(Span 切片,零分配)</summary>
    private static async IAsyncEnumerable<string> SplitLinesAsync(string output, [EnumeratorCancellation] CancellationToken ct = default) {
        var start = 0;
        while (start < output.Length) {
            ct.ThrowIfCancellationRequested();
            var nl = output.IndexOf('\n', start);
            if (nl < 0) { yield return output[start..]; yield break; }
            yield return output[start..nl];
            start = nl + 1;
        }
    }

    /// <summary>
    /// 计算字符预算内可显示的最大行数 — 行数主约束 与 字符安全阀 取交集
    /// <para>从第0行起累计字符,超过 charThreshold 则停止;至少返回1行避免空输出</para>
    /// </summary>
    private static int ComputeMaxLinesWithinCharBudget(IReadOnlyList<(int Start, int Length)> ranges, int pageSize, int charThreshold) {
        var limit = Math.Min(pageSize, ranges.Count);
        var accumChars = 0;
        for (var i = 0; i < limit; i++) {
            accumChars += ranges[i].Length + 1; // +1 for newline
            if (accumChars > charThreshold) return Math.Max(i, 1);
        }
        return limit;
    }

    /// <summary>
    /// 为多行输出加行号(单行不加,保持简洁)
    /// </summary>
    private static string AddLineNumbersIfMultiLine(string output, int effectiveSkip, bool compactLinePrefix, bool addLineNumbers) {
        if (!addLineNumbers) return output;
        var ranges = LineSpanIndexer.BuildLineRanges(output.AsSpan());
        if (ranges.Count <= 1) return output;
        var sb = new StringBuilder(output.Length + ranges.Count * 8);
        var span = output.AsSpan();
        for (var i = 0; i < ranges.Count; i++) {
            var (start, length) = ranges[i];
            var line = span.Slice(start, length).ToString();
            sb.Append(LineNumberFormatter.Format(effectiveSkip + i + 1, line, compactLinePrefix));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// 跳过前 N 行 — 偏移量分页
    /// </summary>
    private static string SkipLines(string output, int skipCount) {
        if (skipCount <= 0) return output;
        var ranges = LineSpanIndexer.BuildLineRanges(output.AsSpan());
        if (skipCount >= ranges.Count) return $"[已跳过全部 {ranges.Count} 行，无更多内容]";
        var sb = new StringBuilder(output.Length - ranges[skipCount - 1].Start);
        var span = output.AsSpan();
        for (var i = skipCount; i < ranges.Count; i++) {
            sb.Append(span.Slice(ranges[i].Start, ranges[i].Length));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// 获取输出截断阈值 — JCC_MAX_OUTPUT_CHARS 环境变量(默认 30000, 对齐 bash)
    /// </summary>
    private static int GetMaxOutputChars() {
        var env = Environment.GetEnvironmentVariable(ContentReplacementConstants.MaxOutputCharsEnvVar);
        return int.TryParse(env, out var threshold) && threshold > 0 ? threshold : 30000;
    }

    /// <summary>
    /// 获取每页行数 — JCC_PAGE_SIZE 环境变量(默认 20)
    /// <para>行数主约束: 保行完整,CI消息不在行中间截断</para>
    /// <para>与 JCC_MAX_OUTPUT_CHARS 字符安全阀取交集,防极端长行撑爆token预算</para>
    /// </summary>
    private static int GetPageSize() {
        var env = Environment.GetEnvironmentVariable(JccEnvVar.PageSize.ToValue());
        return int.TryParse(env, out var size) && size > 0 ? size : 20;
    }

    /// <summary>
    /// 从 JCC_OUTPUT_FORMAT 环境变量读取默认 verbosity — gh_style/read_offset/未设置=0, compact_json=1, full_json=2
    /// <para>gh_style(默认): 纯文本/表格 + 行号 + 截断</para>
    /// <para>read_offset: 与 gh_style 同(带行号 + 截断),页眉已移除(计算有缺陷)</para>
    /// <para>compact_json: 精简JSON(仅指定字段)</para>
    /// <para>full_json: 完整JSON,不截断不加行号</para>
    /// </summary>
    private static int GetVerbosityFromEnv() {
        var env = Environment.GetEnvironmentVariable(JccEnvVar.OutputFormat.ToValue());
        if (string.Equals(env, "compact_json", StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(env, "full_json", StringComparison.OrdinalIgnoreCase)) return 2;
        return 0; // gh_style / read_offset / 未设置
    }

    /// <summary>
    /// 构建精简成功 ToolResult — 从 JSON body 提取 html_url，只返回确认消息 + URL（不返回整个 JSON body）
    /// <para>用于 Create/Update/Delete 操作，成功时无需返回完整响应体，只给确认 + 可点击链接</para>
    /// </summary>
    internal static ToolResult OkBrief(string jsonBody, string message) {
        var url = TryExtractJsonField(jsonBody, "html_url") ?? TryExtractJsonField(jsonBody, "url");
        return url is not null ? Ok(url, message) : Ok(message);
    }

    /// <summary>
    /// 从 JSON 字符串中提取指定字符串字段值（轻量 Span 解析，不构建 JsonDocument）
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? TryExtractJsonField(string json, string fieldName) {
        var patternLen = fieldName.Length + 4;
        var pattern = patternLen <= 128 ? stackalloc char[patternLen] : new char[patternLen].AsSpan();
        pattern[0] = '"';
        fieldName.AsSpan().CopyTo(pattern[1..]);
        pattern[1 + fieldName.Length] = '"';
        pattern[2 + fieldName.Length] = ':';
        pattern[3 + fieldName.Length] = '"';
        var span = json.AsSpan();
        var idx = span.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        idx += patternLen;
        var end = span[idx..].IndexOf('"');
        if (end < 0) return null;
        var valueStart = idx;
        var valueEnd = idx + end;
        return valueEnd > valueStart ? json[valueStart..valueEnd] : null;
    }

    /// <summary>
    /// GitHub REST API 客户端未配置错误
    /// </summary>
    internal static ToolResult ApiClientNotConfigured() =>
        ToolResultBuilder.Error().WithText("GitHub REST API 客户端未配置（IGitHubApiClient 未注入）").Build();

    /// <summary>
    /// 仓库 owner/repo 解析失败错误
    /// </summary>
    internal static ToolResult RepoNotResolved() =>
        ToolResultBuilder.Error().WithText("无法解析仓库 owner/repo（请传 repo 参数或确保当前目录是 GitHub 仓库）").Build();

    /// <summary>
    /// 从 PR/Issue 编号或 URL 提取数字编号 — 如 "123" → "123", "https://github.com/o/r/pull/123" → "123"
    /// <para>合并原 ParsePrNumber/ParseIssueNumber(逐字符相同的重复实现)</para>
    /// </summary>
    private static string ParseNumberFromRef(string numberOrUrl) {
        if (string.IsNullOrEmpty(numberOrUrl)) return numberOrUrl;
        var lastSlash = numberOrUrl.LastIndexOf('/');
        if (lastSlash < 0) return numberOrUrl;
        return numberOrUrl[(lastSlash + 1)..];
    }

    /// <summary>
    /// 逗号分隔字符串转 List — 如 "bug,feat" → ["bug","feat"]，空/空白返回空 List
    /// <para>DTO 序列化用：Labels/Assignees 等字段从 CSV 参数构建</para>
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static List<string> ParseCsvToList(string? csv) {
        if (string.IsNullOrWhiteSpace(csv)) return new();
        return new(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// 解析 milestone 名称到 ID — GET /repos/{owner}/{repo}/milestones 查找 title 匹配项
    /// <para>系统 gh --milestone 接受 name 而非 ID,需先查 milestones 列表解析</para>
    /// </summary>
    private async Task<int?> ResolveMilestoneIdAsync(IGitHubApiClient client, string owner, string repoName, string milestoneName, CancellationToken ct) {
        var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/milestones", query: new Dictionary<string, string> { ["state"] = "all", ["per_page"] = "100" }, ct: ct).ConfigureAwait(false);
        if (!result.Success) return null;
        try {
            var milestones = JsonSerializer.Deserialize(result.Body, GitHubApiJsonContext.Safe.ListMilestoneItemResponse);
            if (milestones is null) return null;
            foreach (var m in milestones) {
                if (m.Title == milestoneName) return m.Number.Value;
            }
        } catch (Exception ex) { _logger?.LogWarning(ex, "解析 milestones 响应失败"); }
        return null;
    }

}
