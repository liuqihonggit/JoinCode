namespace McpToolDispatch;

/// <summary>GitHub PR 工具 — view/list/diff。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 查看 PR 详情 — 调 REST API 获取 PR 信息，verbose=true 返回完整 JSON（从缓存读），默认精简输出
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrView, "查看 PR 详情(号/标题/状态/URL/body/变更统计)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhPrViewAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolOptions] GitHubCommonOptions common,
        [McpToolParameter("comments=true 附带评论列表", Required = false)] bool? comments = null,
        [McpToolParameter("web=true 只返回 PR 浏览器 URL", Required = false)] bool? web = null,
        [McpToolParameter("强制刷新缓存(默认 false,绕过 detail 10min TTL 直拉最新 state — 已知误导案例: PR 已合并仍显示 open)", Required = false)] bool? refresh = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common.Repo, common.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var apiPath = $"repos/{owner}/{repoName}/pulls/{number}";
            if (refresh == true && _cacheService is { } cache) {
                await cache.EvictApiAsync(apiPath, null, cancellationToken).ConfigureAwait(false);
            }
            if (web == true) {
                var prResult = await client.SendAsync(HttpMethod.Get, apiPath, ct: cancellationToken).ConfigureAwait(false);
                if (!prResult.Success) return Fail(EnrichApiError(prResult.Error, "gh_pr_view", apiPath));
                var url = ExtractHtmlUrl(prResult.Body);
                return string.IsNullOrEmpty(url) ? Fail("无法从 PR 响应中解析 html_url") : Ok(url);
            }
            if (comments == true) {
                var prResult = await client.SendAsync(HttpMethod.Get, apiPath, ct: cancellationToken).ConfigureAwait(false);
                if (!prResult.Success) return Fail(EnrichApiError(prResult.Error, "gh_pr_view", apiPath));
                var summary = FormatGhOutput(prResult.Body, common.Verbosity, common.JsonFields, SummarizePr, "number,title,state,head_branch,user,html_url", common.Jq, common.SkipLines, common.StartLine, "gh_pr_view");
                var commentsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/issues/{number}/comments", ct: cancellationToken).ConfigureAwait(false);
                if (!commentsResult.Success) return Fail(EnrichApiError(commentsResult.Error, "gh_pr_view", $"repos/{owner}/{repoName}/issues/{number}/comments"));
                return Ok($"{summary}\n\n## 评论\n{SummarizeComments(commentsResult.Body)}");
            }
            // statusCheckRollup / autoMergeRequest 都是 GraphQL 字段，REST PR 对象里没有，
            // 走统一增强路径补上（只请求哪个就补哪个，未请求的字段不付额外 API 成本）。
            if (!string.IsNullOrEmpty(common.JsonFields) &&
                (common.JsonFields.Contains("statusCheckRollup", StringComparison.OrdinalIgnoreCase) ||
                 common.JsonFields.Contains("autoMergeRequest", StringComparison.OrdinalIgnoreCase)))
                return await GetPrViewWithRollupAsync(client, owner, repoName, number, common.JsonFields, common.Jq, cancellationToken).ConfigureAwait(false);
            return await GetOrFetchWithCacheAsync(client, apiPath, common.Verbosity, common.JsonFields, SummarizePr, "number,title,state,head_branch,user,html_url", cancellationToken, common.Jq, common.SkipLines, common.StartLine, "gh_pr_view").ConfigureAwait(false);
        }).ConfigureAwait(false);

    /// <summary>
    /// 从 PR JSON 响应提取 html_url 字段 — 用于 web=true 模式
    /// </summary>
    private static string? ExtractHtmlUrl(string json) {
        try {
            var pr = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.PrDetailResponse);
            return pr?.HtmlUrl;
        } catch {
            return null;
        }
    }

    /// <summary>
    /// 精简评论列表 JSON — 提取每条评论的作者和正文，格式: - @login: body
    /// </summary>
    private static string SummarizeComments(string json) {
        try {
            var comments = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListCommentResponse);
            if (comments is null) return json;
            var sb = new StringBuilder(256);
            foreach (var item in comments) sb.AppendLine($"- @{item.User?.Login ?? ""}: {item.Body}");
            return sb.ToString();
        } catch {
            return json;
        }
    }

    /// <summary>
    /// 列出 PR — 支持状态/数量/作者/标签/指派人/分支/draft/搜索过滤，表格格式输出
    /// <para>简单过滤(state/base/head)走 pulls API；复杂过滤(label/assignee/draft/search/author)走 search API</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrList, "列出 PR(支持状态/数量/作者/标签/指派人/分支/draft/搜索过滤)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhPrListAsync(
        [McpToolParameter("状态(open/closed/merged/all,默认 open)", Required = false)] string? state = null,
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolParameter("作者过滤(可选)", Required = false)] string? author = null,
        [McpToolParameter("标签过滤(可选,多个用逗号)", Required = false)] string? label = null,
        [McpToolParameter("指派人过滤(可选)", Required = false)] string? assignee = null,
        [McpToolParameter("目标分支过滤(可选)", Required = false)] string? @base = null,
        [McpToolParameter("源分支过滤(可选)", Required = false)] string? head = null,
        [McpToolParameter("是否 draft PR(可选)", Required = false)] bool? draft = null,
        [McpToolParameter("搜索查询(可选,GitHub search 语法)", Required = false)] string? search = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var pageCount = (limit ?? 30).ToString();
            var stateVal = string.IsNullOrWhiteSpace(state) ? "open" : state;
            var needSearch = NeedSearchApi(label, assignee, draft, search, author);
            var compactFields = "number,title,state,head_branch,updated_at,html_url";
            if (needSearch) {
                var q = BuildPrSearchQuery(owner, repoName, stateVal, author, label, assignee, @base, head, draft, search);
                var query = new Dictionary<string, string> { ["q"] = q, ["per_page"] = pageCount };
                var result = await client.SendAsync(HttpMethod.Get, "search/issues", query: query, ct: cancellationToken).ConfigureAwait(false);
                if (!result.Success) return Fail(result.Error);
                return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizePrList, compactFields, common?.Jq, common?.SkipLines, common?.StartLine, "gh_pr_list"));
            }
            var pullsQuery = new Dictionary<string, string> { ["state"] = stateVal, ["per_page"] = pageCount };
            if (!string.IsNullOrWhiteSpace(@base)) pullsQuery["base"] = @base;
            if (!string.IsNullOrWhiteSpace(head)) pullsQuery["head"] = head;
            var pullsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls", query: pullsQuery, ct: cancellationToken).ConfigureAwait(false);
            if (!pullsResult.Success) return Fail(pullsResult.Error);
            return Ok(FormatGhOutput(pullsResult.Body, common?.Verbosity, common?.JsonFields, SummarizePrList, compactFields, common?.Jq, common?.SkipLines, common?.StartLine, "gh_pr_list"));
        }).ConfigureAwait(false);

    /// <summary>
    /// 判断是否需要走 search API — 有 label/assignee/draft/search/author 任一参数即走 search
    /// </summary>
    private static bool NeedSearchApi(string? label, string? assignee, bool? draft, string? search, string? author)
        => !string.IsNullOrWhiteSpace(label) || !string.IsNullOrWhiteSpace(assignee) || draft == true || !string.IsNullOrWhiteSpace(search) || !string.IsNullOrWhiteSpace(author);

    /// <summary>
    /// 构建 PR search API 查询字符串 — is:pr repo:{owner}/{repo} + 各过滤条件
    /// </summary>
    private static string BuildPrSearchQuery(string owner, string repo, string state, string? author, string? label, string? assignee, string? @base, string? head, bool? draft, string? search) {
        var parts = new List<string> { "is:pr", $"repo:{owner}/{repo}", $"state:{state}" };
        if (!string.IsNullOrWhiteSpace(author)) parts.Add($"author:{author}");
        if (!string.IsNullOrWhiteSpace(assignee)) parts.Add($"assignee:{assignee}");
        if (!string.IsNullOrWhiteSpace(label)) foreach (var l in label.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) parts.Add($"label:{l}");
        if (draft == true) parts.Add("draft:true");
        if (!string.IsNullOrWhiteSpace(@base)) parts.Add($"base:{@base}");
        if (!string.IsNullOrWhiteSpace(head)) parts.Add($"head:{head}");
        if (!string.IsNullOrWhiteSpace(search)) parts.Add(search);
        return string.Join(" ", parts);
    }

    /// <summary>
    /// 查看 PR diff — 调 REST API 获取 PR 的 diff_url 后下载 patch 文本，支持 name-only/exclude 过滤
    /// </summary>

    [McpTool(GitHubToolNameEnumConstants.GhPrDiff, "查看 PR diff(patch 文本,支持 name-only/exclude 过滤)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhPrDiffAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("只显示文件名(可选)", Required = false)] bool? name_only = null,
        [McpToolParameter("排除文件(可选,glob 模式,多个用逗号)", Required = false)] string? exclude = null,
        [McpToolParameter("patch 格式(可选,默认即 patch)", Required = false)] bool? patch = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var number = ParseNumberFromRef(pr_number);
            var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls/{number}", ct: cancellationToken).ConfigureAwait(false);
            if (!prResult.Success) return Fail(prResult.Error);
            string? diffUrl;
            try {
                var prDetail = JsonSerializer.Deserialize(prResult.Body, GitHubApiJsonContext.Safe.PrDetailResponse);
                diffUrl = prDetail?.DiffUrl;
            } catch (Exception ex) {
                _logger?.LogDebug(ex, "解析 PR diff_url 失败");
                diffUrl = null;
            }
            if (string.IsNullOrEmpty(diffUrl)) return Fail("无法从 PR 响应中解析 diff_url");
            var diffResult = await client.SendAsync(HttpMethod.Get, diffUrl, ct: cancellationToken).ConfigureAwait(false);
            if (!diffResult.Success) return Fail(diffResult.Error);
            var diffText = diffResult.Body;
            if (!string.IsNullOrWhiteSpace(exclude)) diffText = FilterDiffByExclude(diffText, exclude);
            if (name_only == true) diffText = ExtractDiffFileNames(diffText);
            return Ok(diffText);
        }).ConfigureAwait(false);

    /// <summary>
    /// 从 diff 文本提取文件名列表 — 解析每段 diff --git a/path b/path 头
    /// </summary>
    private static string ExtractDiffFileNames(string diffText) {
        var sb = new StringBuilder(256);
        var span = diffText.AsSpan();
        while (!span.IsEmpty) {
            var nlIdx = span.IndexOf('\n');
            var line = nlIdx < 0 ? span : span[..nlIdx];
            span = nlIdx < 0 ? default : span[(nlIdx + 1)..];
            if (line.StartsWith("diff --git ", StringComparison.Ordinal)) {
                var filePath = ExtractFilePathFromDiffHeader(line);
                if (filePath is not null) sb.AppendLine(filePath);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// 从 diff --git a/path b/path 头提取文件路径
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? ExtractFilePathFromDiffHeader(ReadOnlySpan<char> line) {
        var rest = line.Slice("diff --git ".Length);
        var spaceIdx = rest.IndexOf(' ');
        if (spaceIdx > 0) {
            var path = rest.Slice(spaceIdx + 1);
            if (path.StartsWith("b/")) path = path.Slice(2);
            return path.ToString();
        }
        return null;
    }

    /// <summary>
    /// 按 glob 模式过滤 diff 段 — 排除文件名匹配任一模式的段
    /// </summary>
    private static string FilterDiffByExclude(string diffText, string excludePatterns) {
        var patterns = excludePatterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var segments = new List<(string FileName, string Content)>();
        var currentSb = new StringBuilder();
        string? currentFile = null;
        var span = diffText.AsSpan();
        while (!span.IsEmpty) {
            var nlIdx = span.IndexOf('\n');
            var line = nlIdx < 0 ? span : span[..nlIdx];
            span = nlIdx < 0 ? default : span[(nlIdx + 1)..];
            if (line.StartsWith("diff --git ", StringComparison.Ordinal)) {
                if (currentSb.Length > 0 && currentFile is not null) segments.Add((currentFile, currentSb.ToString()));
                currentSb = new StringBuilder();
                currentFile = ExtractFilePathFromDiffHeader(line);
            }
            currentSb.Append(line).AppendLine();
        }
        if (currentSb.Length > 0 && currentFile is not null) segments.Add((currentFile, currentSb.ToString()));
        var result = new StringBuilder();
        foreach (var (fileName, content) in segments) {
            var excluded = false;
            foreach (var p in patterns) {
                if (MatchesGlob(fileName, p)) { excluded = true; break; }
            }
            if (!excluded) result.Append(content);
        }
        return result.ToString();
    }

    /// <summary>
    /// 简单 glob 匹配 — * 匹配任意字符序列, ? 匹配单字符(O(n) 无 GC)
    /// </summary>
    private static bool MatchesGlob(string path, string pattern) {
        int p = 0, g = 0, starP = -1, starG = -1;
        while (p < path.Length) {
            if (g < pattern.Length && (pattern[g] == path[p] || pattern[g] == '?')) { p++; g++; }
            else if (g < pattern.Length && pattern[g] == '*') { starG = g; starP = p; g++; }
            else if (starG != -1) { g = starG + 1; p = starP + 1; starP++; }
            else return false;
        }
        while (g < pattern.Length && pattern[g] == '*') g++;
        return g == pattern.Length;
    }
}
