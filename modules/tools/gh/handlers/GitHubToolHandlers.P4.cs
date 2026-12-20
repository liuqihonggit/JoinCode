namespace McpToolDispatch;

/// <summary>
/// GitHub P4 命令工具 — browse/cache/ruleset/status/codespace/discussion/project/alias/extension/licenses
/// <para>低频命令组，直调 GitHub REST API 或 GraphQL（ADR 0073）</para>
/// </summary>
public partial class GitHubToolHandlers {

    /// <summary>
    /// 构建 GraphQL 请求 JSON — 用 DTO 序列化，自动转义双引号，消除内插原始字符串的 } 转义问题
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string BuildGraphQL(string query)
        => JsonSerializer.Serialize(new GraphQLRequest { Query = query }, GitHubApiJsonContext.Safe.GraphQLRequest);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsHexString(string s) {
        var span = s.AsSpan();
        var i = 0;
        var len = span.Length;

        if (Vector128<ushort>.IsSupported) {
            var v0 = Vector128.Create((ushort)'0');
            var v9 = Vector128.Create((ushort)'9');
            var va = Vector128.Create((ushort)'a');
            var vf = Vector128.Create((ushort)'f');
            var allOnes = Vector128<ushort>.AllBitsSet;

            for (; i + 8 <= len; i += 8) {
                var vec = Vector128.Create(span[i], span[i + 1], span[i + 2], span[i + 3], span[i + 4], span[i + 5], span[i + 6], span[i + 7]);
                var isDigit = Vector128.GreaterThanOrEqual(vec, v0) & Vector128.LessThanOrEqual(vec, v9);
                var isLower = Vector128.GreaterThanOrEqual(vec, va) & Vector128.LessThanOrEqual(vec, vf);
                if (!Vector128.EqualsAll(isDigit | isLower, allOnes)) return false;
            }
        }

        for (; i < len; i++) {
            var c = span[i];
            if ((uint)(c - '0') >= 10u && (uint)(c - 'a') >= 6u) return false;
        }
        return true;
    }

    private static string EscapeGraphQLString(string s) {
        var sb = new StringBuilder(s.Length + 4);
        foreach (var c in s) {
            if (c == '\\') sb.Append("\\\\");
            else if (c == '"') sb.Append("\\\"");
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // === Browse ===

    /// <summary>
    /// 在浏览器中打开仓库/Issue/PR/commit 等 — 构造 GitHub URL，no_browser=true 只返回 URL
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhBrowse, "在浏览器中打开仓库/Issue/PR/commit(或只返回 URL)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhBrowseAsync(
        [McpToolParameter("Issue/PR 编号、文件路径或 commit SHA(可选)", Required = false)] string? target = null,
        [McpToolParameter("分支名(可选)", Required = false)] string? branch = null,
        [McpToolParameter("commit SHA(可选,默认最新)", Required = false)] string? commit = null,
        [McpToolParameter("打开 actions 页(可选)", Required = false)] bool? actions = null,
        [McpToolParameter("打开 releases 页(可选)", Required = false)] bool? releases = null,
        [McpToolParameter("打开 projects 页(可选)", Required = false)] bool? projects = null,
        [McpToolParameter("打开 settings 页(可选)", Required = false)] bool? settings = null,
        [McpToolParameter("打开 blame 视图(可选)", Required = false)] bool? blame = null,
        [McpToolParameter("只返回 URL 不打开浏览器(默认 false)", Required = false)] bool? no_browser = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var url = $"https://github.com/{owner}/{repoName}";
            if (actions == true) url += "/actions";
            else if (releases == true) url += "/releases";
            else if (projects == true) url += "/projects";
            else if (settings == true) url += "/settings";
            else if (!string.IsNullOrWhiteSpace(branch)) url += $"/tree/{branch}";
            else if (!string.IsNullOrWhiteSpace(commit)) url += $"/commit/{commit}";
            else if (!string.IsNullOrWhiteSpace(target)) {
                if (int.TryParse(target, out var num)) url += $"/issues/{num}";
                else if (target.Length == 40 && IsHexString(target)) url += $"/commit/{target}";
                else url += $"/tree/HEAD/{target}";
            }
            if (blame == true && !string.IsNullOrWhiteSpace(target)) url = $"https://github.com/{owner}/{repoName}/blame/HEAD/{target}";
            return Ok(url, no_browser == true ? "URL:" : "在浏览器中打开（设 no_browser=true 只返回 URL）:");
        }).ConfigureAwait(false);

    // === Cache（Actions 缓存）===

    /// <summary>
    /// 列出 Actions 缓存 — 调 GET /actions/caches，支持 branch/ref/key 过滤
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCacheList, "列出 Actions 缓存(支持 branch/ref/key 过滤)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhCacheListAsync(
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolParameter("分支过滤(可选)", Required = false)] string? branch = null,
        [McpToolParameter("ref 过滤(可选)", Required = false)] string? @ref = null,
        [McpToolParameter("key 过滤(可选,模糊匹配)", Required = false)] string? key = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var query = new Dictionary<string, string> { ["per_page"] = (limit ?? 30).ToString() };
            if (!string.IsNullOrWhiteSpace(branch)) query["ref"] = $"refs/heads/{branch}";
            if (!string.IsNullOrWhiteSpace(@ref)) query["ref"] = @ref;
            if (!string.IsNullOrWhiteSpace(key)) query["key"] = key;
            var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/caches", query: query, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeCacheList, "id,key,ref,size_in_megabytes,last_used_at", common?.Jq, common?.SkipLines, common?.StartLine, "gh_cache_list"));
        }).ConfigureAwait(false);

    /// <summary>精简缓存列表 — 表格格式(id, key, ref, size, last_used)</summary>
    private static string SummarizeCacheList(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.CacheListResponse);
            if (resp is null || resp.ActionsCaches is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine($"共 {resp.TotalCount} 个缓存");
            sb.AppendLine("ID\tKey\tRef\t大小(MB)\t最后使用");
            foreach (var c in resp.ActionsCaches) {
                var size = c.SizeInBytes / 1024.0 / 1024.0;
                sb.AppendLine($"{c.Id}\t{c.Key}\t{c.Ref}\t{size:F1}\t{c.LastUsedAt ?? ""}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析缓存列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 删除 Actions 缓存 — 调 DELETE /actions/caches/{id}，all=true 删除全部
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCacheDelete, "删除 Actions 缓存(指定 ID 或 all=true 删全部)", "github")]
    public async Task<ToolResult> GhCacheDeleteAsync(
        [McpToolParameter("缓存 ID(可选,all=true 时忽略)", Required = false)] long? cache_id = null,
        [McpToolParameter("删除全部缓存(默认 false)", Required = false)] bool? all = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            if (all == true) {
                var listResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/caches", ct: cancellationToken).ConfigureAwait(false);
                if (!listResult.Success) return Fail(listResult.Error);
                var cacheList = JsonSerializer.Deserialize(listResult.Body, GitHubApiJsonContext.Safe.CacheListResponse);
                if (cacheList is null || (cacheList.ActionsCaches?.Count ?? 0) == 0) return Ok("无缓存可删除");
                var count = 0;
                foreach (var c in cacheList.ActionsCaches ?? []) {
                    if (c.Id.Value > 0) {
                        var delResult = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/actions/caches/{c.Id.Value}", ct: cancellationToken).ConfigureAwait(false);
                        if (delResult.Success) count++;
                    }
                }
                return Ok($"已删除 {count} 个缓存");
            }
            if (cache_id is null or <= 0) return Fail("需要 cache_id 或 all=true");
            var result = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/actions/caches/{cache_id}", ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已删除缓存 {cache_id}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 清理本地 LSM 日志缓存 — 立即扫描所有 gh: 前缀 key 并删除(含过期+未过期),用于验证链路或释放空间
    /// <para>与 KvStoreTtlCleanupService 不同: 本命令立即删除全部,定时服务只删过期</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCacheClearLog, "立即清理本地日志缓存(LSM-Tree,gh:前缀全部删除)", "github")]
    public async Task<ToolResult> GhCacheClearLogAsync(
        [McpToolParameter("仅删过期(默认 false=删全部 gh: 前缀)", Required = false)] bool? expired_only = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(null, null, cancellationToken, async (_, _, _) => {
            if (_cacheService is null) return Fail("KV 存储未配置,无法清理");
            var deleted = 0;
            var expiredOnly = expired_only == true;
            await foreach (var (key, value) in _cacheService.ScanAllGhAsync(cancellationToken).ConfigureAwait(false)) {
                if (expiredOnly && !KvStoreTtlExtensions.IsExpired(value)) continue;
                await _cacheService.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
                deleted++;
            }
            return Ok($"已清理 {deleted} 个本地日志缓存条目{(expiredOnly ? "(仅过期)" : "(全部)")}。");
        }).ConfigureAwait(false);

    // === Ruleset（仓库规则集）===

    /// <summary>
    /// 列出仓库规则集 — 调 GET /rulesets，支持 org 范围
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRulesetList, "列出仓库/组织规则集", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhRulesetListAsync(
        [McpToolParameter("组织名(可选,列出组织级规则集)", Required = false)] string? org = null,
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var query = new Dictionary<string, string> { ["per_page"] = (limit ?? 30).ToString() };
            var path = !string.IsNullOrWhiteSpace(org) ? $"orgs/{org}/rulesets" : $"repos/{owner}/{repoName}/rulesets";
            var result = await client.SendAsync(HttpMethod.Get, path, query: query, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(EnrichApiError(result.Error, "gh_ruleset_list", path));
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeRulesetList, "id,name,target,enforcement", common?.Jq, common?.SkipLines, common?.StartLine, "gh_ruleset_list"));
        }).ConfigureAwait(false);

    /// <summary>精简规则集列表 — 表格格式(id, name, target, enforcement)</summary>
    private static string SummarizeRulesetList(string json) {
        try {
            var rulesets = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListRulesetResponse);
            if (rulesets is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine("ID\t名称\t目标\t执行级别");
            foreach (var r in rulesets) {
                sb.AppendLine($"{r.Id}\t{r.Name}\t{r.Target ?? ""}\t{r.Enforcement ?? ""}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析规则集列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 查看规则集详情 — 调 GET /rulesets/{id}
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRulesetView, "查看规则集详情", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhRulesetViewAsync(
        [McpToolParameter("规则集 ID", Required = true)] long ruleset_id,
        [McpToolParameter("组织名(可选,查看组织级规则集)", Required = false)] string? org = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var path = !string.IsNullOrWhiteSpace(org) ? $"orgs/{org}/rulesets/{ruleset_id}" : $"repos/{owner}/{repoName}/rulesets/{ruleset_id}";
            var result = await client.SendAsync(HttpMethod.Get, path, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(EnrichApiError(result.Error, "gh_ruleset_view", path));
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeRulesetView, "id,name,target,enforcement,html_url", common?.Jq, common?.SkipLines, common?.StartLine, "gh_ruleset_view"));
        }).ConfigureAwait(false);

    /// <summary>精简规则集详情 — 人类可读文本</summary>
    private static string SummarizeRulesetView(string json) {
        try {
            var r = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.RulesetResponse);
            if (r is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine($"Ruleset: {r.Name} (ID: {r.Id})");
            sb.AppendLine($"Target: {r.Target ?? ""}  Enforcement: {r.Enforcement ?? ""}");
            return sb.ToString().TrimEnd();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_ruleset_view", json, ex); }
    }

    /// <summary>
    /// 检查分支适用的规则 — 调 GET /rulesets-rs/{branch}
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRulesetCheck, "检查分支适用的规则集", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhRulesetCheckAsync(
        [McpToolParameter("分支名", Required = true)] string branch,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/rulesets-rs/{branch}", ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? Ok(result.Body) : Fail(EnrichApiError(result.Error, "gh_ruleset_check", $"repos/{owner}/{repoName}/rulesets-rs/{branch}"));
        }).ConfigureAwait(false);

    // === Status（跨仓库状态）===

    /// <summary>
    /// 跨仓库状态 — 聚合 assigned issues/PRs、review requests、mentions
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhStatus, "跨仓库状态(指派的 issue/PR、审查请求、提及)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhStatusAsync(
        [McpToolParameter("组织名(可选,限定组织范围)", Required = false)] string? org = null,
        [McpToolParameter("排除仓库(可选,逗号分隔 owner/repo)", Required = false)] string? exclude = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        using var fallbackScope = GitHubToolFallback.BeginScope();
        var excludeSet = exclude?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet() ?? new HashSet<string>();
        var orgFilter = !string.IsNullOrWhiteSpace(org) ? $" org:{org}" : "";
        var sb = new StringBuilder(512);

        var assignedIssues = await _apiClient.SendAsync(HttpMethod.Get, "search/issues", query: new Dictionary<string, string> { ["q"] = $"is:issue is:open assignee:@me{orgFilter}", ["per_page"] = "20" }, ct: cancellationToken).ConfigureAwait(false);
        if (assignedIssues.Success) sb.AppendLine("=== 指派的 Issue ===").AppendLine(SummarizeSearchResults(assignedIssues.Body, excludeSet));

        var assignedPrs = await _apiClient.SendAsync(HttpMethod.Get, "search/issues", query: new Dictionary<string, string> { ["q"] = $"is:pr is:open assignee:@me{orgFilter}", ["per_page"] = "20" }, ct: cancellationToken).ConfigureAwait(false);
        if (assignedPrs.Success) sb.AppendLine("=== 指派的 PR ===").AppendLine(SummarizeSearchResults(assignedPrs.Body, excludeSet));

        var reviewRequests = await _apiClient.SendAsync(HttpMethod.Get, "search/issues", query: new Dictionary<string, string> { ["q"] = $"is:pr is:open review-requested:@me{orgFilter}", ["per_page"] = "20" }, ct: cancellationToken).ConfigureAwait(false);
        if (reviewRequests.Success) sb.AppendLine("=== 审查请求 ===").AppendLine(SummarizeSearchResults(reviewRequests.Body, excludeSet));

        var mentions = await _apiClient.SendAsync(HttpMethod.Get, "search/issues", query: new Dictionary<string, string> { ["q"] = $"is:open mentions:@me{orgFilter}", ["per_page"] = "20" }, ct: cancellationToken).ConfigureAwait(false);
        if (mentions.Success) sb.AppendLine("=== 提及 ===").AppendLine(SummarizeSearchResults(mentions.Body, excludeSet));

        return Ok(fallbackScope.Complete(sb.ToString()));
    }

    /// <summary>精简搜索结果 — 表格格式(repo, number, title)，支持 exclude 过滤</summary>
    private static string SummarizeSearchResults(string json, HashSet<string> excludeSet) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.SearchIssueResponse);
            if (resp is null) return "";
            var sb = new StringBuilder(256);
            foreach (var item in resp.Items) {
                var repoUrl = item.RepositoryUrl ?? "";
                var repoName = repoUrl.EndsWith("/repos") ? "" : repoUrl[(repoUrl.LastIndexOf("/repos/") + 7)..];
                if (excludeSet.Contains(repoName)) continue;
                sb.AppendLine($"{repoName}#{item.Number}\t{item.State}\t{item.Title}");
            }
            return sb.ToString();
        } catch (Exception ex) { return GitHubToolFallback.RawJson("summarize_search_results", json, ex); }
    }

    // === Codespace ===

    /// <summary>
    /// 列出 Codespace — 调 GET /user/codespaces
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCodespaceList, "列出 Codespace", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhCodespaceListAsync(
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var query = new Dictionary<string, string> { ["per_page"] = (limit ?? 30).ToString() };
        var path = "user/codespaces";
        if (common?.Repo is { } repoVal && !string.IsNullOrWhiteSpace(repoVal)) {
            var parsed = ParseGitHubRepoRef(repoVal);
            if (parsed is not null) path = $"repos/{parsed.Value.owner}/{parsed.Value.repo}/codespaces";
        }
        var result = await _apiClient.SendAsync(HttpMethod.Get, path, query: query, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(EnrichApiError(result.Error, "gh_codespace_list", path));
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeCodespaceList, "name,display_name,state,repository", common?.Jq, common?.SkipLines, common?.StartLine, "gh_codespace_list"));
    }

    /// <summary>精简 Codespace 列表 — 表格格式(name, display_name, repo, state, branch)</summary>
    private static string SummarizeCodespaceList(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.CodespaceListResponse);
            if (resp is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine("名称\t显示名\t仓库\t状态\t分支");
            foreach (var c in resp.Codespaces) {
                var repo = c.Repository?.FullName ?? "";
                var branch = c.GitStatus?.Ref ?? "";
                sb.AppendLine($"{c.Name}\t{c.DisplayName ?? ""}\t{repo}\t{c.State ?? ""}\t{branch}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析 Codespace 列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 创建 Codespace — 调 POST /user/codespaces，需指定仓库 + 分支
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCodespaceCreate, "创建 Codespace(需指定仓库+分支)", "github")]
    public async Task<ToolResult> GhCodespaceCreateAsync(
        [McpToolParameter("仓库名(owner/repo)", Required = true)] string repo,
        [McpToolParameter("分支名(可选,默认仓库默认分支)", Required = false)] string? branch = null,
        [McpToolParameter("machine 类型(可选,如 basicLinux32gb)", Required = false)] string? machine = null,
        [McpToolParameter("devcontainer 路径(可选)", Required = false)] string? devcontainer_path = null,
        [McpToolParameter("显示名(可选)", Required = false)] string? display_name = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var parsed = ParseGitHubRepoRef(repo);
        if (parsed is null) return Fail("仓库名格式错误，应为 owner/repo");
        var (owner, repoName) = parsed.Value;
        var body = JsonSerializer.Serialize(new CodespaceCreateRequest {
            RepositoryId = 0,
            Ref = branch,
            Machine = machine,
            DevcontainerPath = devcontainer_path,
            DisplayName = display_name
        }, GitHubApiJsonContext.Safe.CodespaceCreateRequest);
        var repoResult = await _apiClient.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}", ct: cancellationToken).ConfigureAwait(false);
        if (!repoResult.Success) return Fail(EnrichApiError(repoResult.Error, "gh_codespace_create", $"repos/{owner}/{repoName}"));
        var repoDetail = JsonSerializer.Deserialize(repoResult.Body, GitHubApiJsonContext.Safe.RepoDetailResponse);
        if (repoDetail is null || repoDetail.Id.Value == 0) return Fail("无法获取仓库 ID");
        body = JsonSerializer.Serialize(new CodespaceCreateRequest {
            RepositoryId = repoDetail.Id.Value,
            Ref = branch,
            Machine = machine,
            DevcontainerPath = devcontainer_path,
            DisplayName = display_name
        }, GitHubApiJsonContext.Safe.CodespaceCreateRequest);
        var result = await _apiClient.SendAsync(HttpMethod.Post, "user/codespaces", body, ct: cancellationToken).ConfigureAwait(false);
        return result.Success ? OkBrief(result.Body, $"已创建 Codespace for {repo}") : Fail(EnrichApiError(result.Error, "gh_codespace_create", "user/codespaces"));
    }

    /// <summary>
    /// 删除 Codespace — 调 DELETE /user/codespaces/{name}
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCodespaceDelete, "删除 Codespace", "github")]
    public async Task<ToolResult> GhCodespaceDeleteAsync(
        [McpToolParameter("Codespace 名称", Required = true)] string codespace_name,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var result = await _apiClient.SendAsync(HttpMethod.Delete, $"user/codespaces/{codespace_name}", ct: cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok($"已删除 Codespace {codespace_name}") : Fail(EnrichApiError(result.Error, "gh_codespace_delete", $"user/codespaces/{codespace_name}"));
    }

    /// <summary>
    /// 在 VS Code 中打开 Codespace — 简化提示（需 gh cs code CLI 交互）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCodespaceCode, "在 VS Code 中打开 Codespace(提示用系统 gh)", "github", ConcurrencySafe = true)]
    public Task<ToolResult> GhCodespaceCodeAsync(
        [McpToolParameter("Codespace 名称(可选,默认最新)", Required = false)] string? codespace_name = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Ok($"请在终端运行: gh cs code{(string.IsNullOrWhiteSpace(codespace_name) ? "" : $" -c {codespace_name}")}\n（VS Code 打开 Codespace 需要 gh CLI 交互，无法通过 API 完成）"));

    /// <summary>
    /// SSH 到 Codespace — 简化提示（需 gh cs ssh CLI 交互）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCodespaceSsh, "SSH 到 Codespace(提示用系统 gh)", "github", ConcurrencySafe = true)]
    public Task<ToolResult> GhCodespaceSshAsync(
        [McpToolParameter("Codespace 名称(可选,默认最新)", Required = false)] string? codespace_name = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Ok($"请在终端运行: gh cs ssh{(string.IsNullOrWhiteSpace(codespace_name) ? "" : $" -c {codespace_name}")}\n（SSH 到 Codespace 需要 gh CLI 交互，无法通过 API 完成）"));

    // === Discussion（GraphQL）===
}
