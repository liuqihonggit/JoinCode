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
        } catch { return json; }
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

        return Ok(sb.ToString());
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
        } catch { return ""; }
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

    /// <summary>
    /// 列出 Discussion — 调 GraphQL 查询 repository.discussions
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionList, "列出 Discussion(GraphQL)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhDiscussionListAsync(
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var first = Math.Min(limit ?? 30, 100);
            var graphql = BuildGraphQL($"query{{repository(owner:\"{owner}\",name:\"{repoName}\"){{discussions(first:{first}){{nodes{{number title author{{login}} category{{name}} createdAt}}}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            if (!result.Success) return Fail(result.Error);
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeDiscussionList, "number,title,author,category,createdAt", common?.Jq, common?.SkipLines, common?.StartLine, "gh_discussion_list"));
        }).ConfigureAwait(false);

    /// <summary>精简 Discussion 列表 — 表格格式(number, title, author, category)</summary>
    private static string SummarizeDiscussionList(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionListWrapperResponse);
            var nodes = resp?.Data?.Repository?.Discussions.Nodes;
            if (nodes is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine("编号\t标题\t作者\t分类\t创建时间");
            foreach (var d in nodes) {
                sb.AppendLine($"{d.Number}\t{d.Title}\t{d.Author?.Login ?? ""}\t{d.Category?.Name ?? ""}\t{d.CreatedAt ?? ""}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析 Discussion 列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 查看 Discussion 详情 — 调 GraphQL 查询 repository.discussion(number)
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionView, "查看 Discussion 详情(GraphQL)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhDiscussionViewAsync(
        [McpToolParameter("Discussion 编号", Required = true)] int number,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var graphql = BuildGraphQL($"query{{repository(owner:\"{owner}\",name:\"{repoName}\"){{discussion(number:{number}){{number title body author{{login}} category{{name}} createdAt url}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            if (!result.Success) return Fail(result.Error);
            return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeDiscussionView, "number,title,body,author,category,createdAt,url", common?.Jq, common?.SkipLines, common?.StartLine, "gh_discussion_view"));
        }).ConfigureAwait(false);

    /// <summary>精简 Discussion 详情 — 人类可读文本</summary>
    private static string SummarizeDiscussionView(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionViewWrapperResponse);
            var node = resp?.Data?.Repository?.Discussion;
            if (node is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine($"#{node.Number} {node.Title}");
            sb.AppendLine($"By: @{node.Author?.Login ?? ""}");
            if (!string.IsNullOrEmpty(node.Body)) sb.AppendLine(node.Body);
            return sb.ToString().TrimEnd();
        } catch { return json; }
    }

    /// <summary>
    /// 创建 Discussion — 调 GraphQL mutation createDiscussion，需 discussion category ID
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionCreate, "创建 Discussion(GraphQL,需分类)", "github")]
    public async Task<ToolResult> GhDiscussionCreateAsync(
        [McpToolParameter("标题", Required = true)] string title,
        [McpToolParameter("正文", Required = true)] string body,
        [McpToolParameter("分类名(如 General/Q&A/Ideas)", Required = true)] string category,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var catQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name=\"{repoName}\"){{discussionCategories(first:50){{nodes{{id name}}}}}}}}");
            var catResult = await client.SendAsync(HttpMethod.Post, "graphql", catQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(catResult.Body) is { } gqlError) return gqlError; }
            if (!catResult.Success) return Fail(catResult.Error);
            string? categoryId = null;
            try {
                var catResp = JsonSerializer.Deserialize(catResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionCategoryListWrapperResponse);
                var cats = catResp?.Data?.Repository?.DiscussionCategories.Nodes;
                if (cats is not null) {
                    foreach (var c in cats) {
                        if (c.Name == category) {
                            categoryId = c.Id;
                            break;
                        }
                    }
                }
            } catch (Exception ex) { return Fail($"解析分类失败: {ex.Message}"); }
            if (categoryId is null) return Fail($"未找到分类 '{category}'");
            var repoIdQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name:\"{repoName}\"){{id}}}}");
            var repoIdResult = await client.SendAsync(HttpMethod.Post, "graphql", repoIdQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(repoIdResult.Body) is { } gqlError) return gqlError; }
            if (!repoIdResult.Success) return Fail(repoIdResult.Error);
            string? repoId = null;
            try {
                var ridResp = JsonSerializer.Deserialize(repoIdResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseGraphQLNodeIdResponse);
                repoId = ridResp?.Data?.Repository?.Id;
            } catch (Exception ex) { return Fail($"解析仓库 ID 失败: {ex.Message}"); }
            if (repoId is null) return Fail("无法获取仓库 node_id");
            var escapedTitle = EscapeGraphQLString(title);
            var escapedBody = EscapeGraphQLString(body);
            var mutation = BuildGraphQL($"mutation{{createDiscussion(input:{{repositoryId:\"{repoId}\",categoryId:\"{categoryId}\",title:\"{escapedTitle}\",body:\"{escapedBody}\"}}){{discussion{{number url}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            return OkBrief(result.Body, $"已创建 Discussion: {title}");
        }).ConfigureAwait(false);

    /// <summary>
    /// 编辑 Discussion — 调 GraphQL mutation updateDiscussion
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionEdit, "编辑 Discussion(GraphQL)", "github")]
    public async Task<ToolResult> GhDiscussionEditAsync(
        [McpToolParameter("Discussion 编号", Required = true)] int number,
        [McpToolParameter("新标题(可选)", Required = false)] string? title = null,
        [McpToolParameter("新正文(可选)", Required = false)] string? body = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var idQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name=\"{repoName}\"){{discussion(number:{number}){{id}}}}}}");
            var idResult = await client.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
            if (!idResult.Success) return Fail(idResult.Error);
            string? discussionId = null;
            try {
                var idResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionSingleWrapperResponse);
                discussionId = idResp?.Data?.Repository?.Discussion?.Id;
            } catch (Exception ex) { return Fail($"解析 Discussion ID 失败: {ex.Message}"); }
            if (discussionId is null) return Fail("无法获取 Discussion node_id");
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(title)) parts.Add($"title:\"{EscapeGraphQLString(title)}\"");
            if (!string.IsNullOrWhiteSpace(body)) parts.Add($"body:\"{EscapeGraphQLString(body)}\"");
            if (parts.Count == 0) return Fail("需要 title 或 body 至少一个");
            var inputFields = string.Join(",", parts);
            var mutation = BuildGraphQL($"mutation{{updateDiscussion(input:{{discussionId:\"{discussionId}\",{inputFields}}}){{discussion{{number url}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            return OkBrief(result.Body, $"已编辑 Discussion #{number}");
        }).ConfigureAwait(false);

    /// <summary>
    /// 评论 Discussion — 调 GraphQL mutation addDiscussionComment
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhDiscussionComment, "评论 Discussion(GraphQL)", "github")]
    public async Task<ToolResult> GhDiscussionCommentAsync(
        [McpToolParameter("Discussion 编号", Required = true)] int number,
        [McpToolParameter("评论内容", Required = true)] string body,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var idQuery = BuildGraphQL($"query{{repository(owner:\"{owner}\",name=\"{repoName}\"){{discussion(number:{number}){{id}}}}}}");
            var idResult = await client.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
            if (!idResult.Success) return Fail(idResult.Error);
            string? discussionId = null;
            try {
                var idResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLRepositoryResponseDiscussionSingleWrapperResponse);
                discussionId = idResp?.Data?.Repository?.Discussion?.Id;
            } catch (Exception ex) { return Fail($"解析 Discussion ID 失败: {ex.Message}"); }
            if (discussionId is null) return Fail("无法获取 Discussion node_id");
            var escapedBody = EscapeGraphQLString(body);
            var mutation = BuildGraphQL($"mutation{{addDiscussionComment(input:{{discussionId:\"{discussionId}\",body:\"{escapedBody}\"}}){{comment{{id}}}}}}");
            var result = await client.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(result.Error);
            { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
            return OkBrief(result.Body, $"已评论 Discussion #{number}");
        }).ConfigureAwait(false);

    // === Project（GraphQL）===

    /// <summary>
    /// 列出 Project — 调 GraphQL 查询 user.projectsV2 或 organization.projectsV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectList, "列出 Project(GraphQL v2)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhProjectListAsync(
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var first = Math.Min(limit ?? 30, 100);
        string graphql;
        if (!string.IsNullOrWhiteSpace(owner))
            graphql = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectsV2(first:{first}){{nodes{{number title url closed}}}}}}}}");
        else
            graphql = BuildGraphQL($"query{{viewer{{projectsV2(first:{first}){{nodes{{number title url closed}}}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeProjectList, "number,title,closed,url", common?.Jq, common?.SkipLines, common?.StartLine, "gh_project_list"));
    }

    /// <summary>精简 Project 列表 — 表格格式(number, title, state, url)</summary>
    private static string SummarizeProjectList(string json) {
        try {
            var sb = new StringBuilder(256);
            sb.AppendLine("编号\t标题\t状态\tURL");
            List<ProjectListItemResponse>? nodes = null;
            var orgResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectListWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                nodes = orgResp.Data.Organization.ProjectsV2.Nodes;
            else {
                var viewerResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectListWrapperResponse);
                nodes = viewerResp?.Data?.Viewer?.ProjectsV2.Nodes;
            }
            if (nodes is null) return json;
            foreach (var p in nodes) {
                sb.AppendLine($"{p.Number}\t{p.Title}\t{(p.Closed ? "closed" : "open")}\t{p.Url ?? ""}");
            }
            return sb.ToString();
        } catch (Exception ex) { return $"解析 Project 列表失败: {ex.Message}"; }
    }

    /// <summary>
    /// 查看 Project 详情 — 调 GraphQL 查询 organization.projectsV2(number)
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectView, "查看 Project 详情(GraphQL v2)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhProjectViewAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string graphql;
        if (!string.IsNullOrWhiteSpace(owner))
            graphql = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{title url closed items(first:20){{nodes{{content{{...on Issue{{number title}} ...on PullRequest{{number title}}}}}}}}}}}}");
        else
            graphql = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{title url closed items(first:20){{nodes{{content{{...on Issue{{number title}} ...on PullRequest{{number title}}}}}}}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        if (!result.Success) return Fail(result.Error);
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeProjectView, "title,url,closed,items", common?.Jq, common?.SkipLines, common?.StartLine, "gh_project_view"));
    }

    /// <summary>精简 Project 详情 — 人类可读文本</summary>
    private static string SummarizeProjectView(string json) {
        try {
            ProjectDetailResponse? proj = null;
            var orgResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2DetailWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                proj = orgResp.Data.Organization.ProjectV2;
            else {
                var viewerResp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2DetailWrapperResponse);
                proj = viewerResp?.Data?.Viewer?.ProjectV2;
            }
            if (proj is null) return json;
            var sb = new StringBuilder(256);
            sb.AppendLine($"Project: {proj.Title}");
            sb.AppendLine($"State: {(proj.Closed ? "closed" : "open")}  URL: {proj.Url ?? ""}");
            if (proj.Items.Nodes.Count > 0) {
                sb.AppendLine("Items:");
                foreach (var item in proj.Items.Nodes) {
                    if (item.Content is not null)
                        sb.AppendLine($"  #{item.Content.Number} {item.Content.Title}");
                }
            }
            return sb.ToString().TrimEnd();
        } catch { return json; }
    }

    /// <summary>
    /// 创建 Project — 调 GraphQL mutation createProjectV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectCreate, "创建 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectCreateAsync(
        [McpToolParameter("标题", Required = true)] string title,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        var escapedTitle = EscapeGraphQLString(title);
        string graphql;
        if (!string.IsNullOrWhiteSpace(owner))
            graphql = BuildGraphQL($"mutation{{createProjectV2(input:{{ownerId:\"{owner}\",title:\"{escapedTitle}\"}}){{projectV2{{number url}}}}}}");
        else {
            var viewerQuery = BuildGraphQL("query{viewer{id}}");
            var viewerResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", viewerQuery, ct: cancellationToken).ConfigureAwait(false);
            { if (CheckGraphQLError(viewerResult.Body) is { } gqlError) return gqlError; }
            if (!viewerResult.Success) return Fail(viewerResult.Error);
            string? viewerId = null;
            try {
                var vResp = JsonSerializer.Deserialize(viewerResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseGraphQLNodeIdResponse);
                viewerId = vResp?.Data?.Viewer?.Id;
            } catch (Exception ex) { return Fail($"解析用户 ID 失败: {ex.Message}"); }
            if (viewerId is null) return Fail("无法获取用户 node_id");
            graphql = BuildGraphQL($"mutation{{createProjectV2(input:{{ownerId:\"{viewerId}\",title:\"{escapedTitle}\"}}){{projectV2{{number url}}}}}}");
        }
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", graphql, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return OkBrief(result.Body, $"已创建 Project: {title}");
    }

    /// <summary>
    /// 删除 Project — 调 GraphQL mutation deleteProjectV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectDelete, "删除 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectDeleteAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string idQuery;
        if (!string.IsNullOrWhiteSpace(owner))
            idQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{id}}}}}}");
        else
            idQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{id}}}}}}");
        var idResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
        if (!idResult.Success) return Fail(idResult.Error);
        string? projectId = null;
        try {
            var orgResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                projectId = orgResp.Data.Organization.ProjectV2?.Id;
            else {
                var viewerResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
            }
        } catch (Exception ex) { return Fail($"解析 Project ID 失败: {ex.Message}"); }
        if (projectId is null) return Fail("无法获取 Project node_id");
        var mutation = BuildGraphQL($"mutation{{deleteProjectV2(input:{{projectId:\"{projectId}\"}}){{projectV2{{number}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return Ok($"已删除 Project #{number}");
    }

    /// <summary>
    /// 编辑 Project — 调 GraphQL mutation updateProjectV2
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectEdit, "编辑 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectEditAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("新标题(可选)", Required = false)] string? title = null,
        [McpToolParameter("新描述(可选)", Required = false)] string? description = null,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string idQuery;
        if (!string.IsNullOrWhiteSpace(owner))
            idQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{id}}}}}}");
        else
            idQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{id}}}}}}");
        var idResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
        if (!idResult.Success) return Fail(idResult.Error);
        string? projectId = null;
        try {
            var orgResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                projectId = orgResp.Data.Organization.ProjectV2?.Id;
            else {
                var viewerResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
            }
        } catch (Exception ex) { return Fail($"解析 Project ID 失败: {ex.Message}"); }
        if (projectId is null) return Fail("无法获取 Project node_id");
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(title)) parts.Add($"title:\"{EscapeGraphQLString(title)}\"");
        if (!string.IsNullOrWhiteSpace(description)) parts.Add($"shortDescription:\"{EscapeGraphQLString(description)}\"");
        if (parts.Count == 0) return Fail("需要 title 或 description 至少一个");
        var inputFields = string.Join(",", parts);
        var mutation = BuildGraphQL($"mutation{{updateProjectV2(input:{{projectId:\"{projectId}\",{inputFields}}}){{projectV2{{number url}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return OkBrief(result.Body, $"已编辑 Project #{number}");
    }

    /// <summary>
    /// 关闭 Project — 调 GraphQL mutation updateProjectV2(closed=true)
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhProjectClose, "关闭 Project(GraphQL v2)", "github")]
    public async Task<ToolResult> GhProjectCloseAsync(
        [McpToolParameter("Project 编号", Required = true)] int number,
        [McpToolParameter("所有者(用户或组织,可选,默认当前用户)", Required = false)] string? owner = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return ApiClientNotConfigured();
        string idQuery;
        if (!string.IsNullOrWhiteSpace(owner))
            idQuery = BuildGraphQL($"query{{organization(login:\"{owner}\"){{projectV2(number:{number}){{id}}}}}}");
        else
            idQuery = BuildGraphQL($"query{{viewer{{projectV2(number:{number}){{id}}}}}}");
        var idResult = await _apiClient.SendAsync(HttpMethod.Post, "graphql", idQuery, ct: cancellationToken).ConfigureAwait(false);
        { if (CheckGraphQLError(idResult.Body) is { } gqlError) return gqlError; }
        if (!idResult.Success) return Fail(idResult.Error);
        string? projectId = null;
        try {
            var orgResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLOrganizationResponseProjectV2IdWrapperResponse);
            if (orgResp?.Data?.Organization is not null)
                projectId = orgResp.Data.Organization.ProjectV2?.Id;
            else {
                var viewerResp = JsonSerializer.Deserialize(idResult.Body, GitHubApiJsonContext.Safe.GraphQLDataResponseGraphQLViewerResponseProjectV2IdWrapperResponse);
                projectId = viewerResp?.Data?.Viewer?.ProjectV2?.Id;
            }
        } catch (Exception ex) { return Fail($"解析 Project ID 失败: {ex.Message}"); }
        if (projectId is null) return Fail("无法获取 Project node_id");
        var mutation = BuildGraphQL($"mutation{{updateProjectV2(input:{{projectId:\"{projectId}\",closed:true}}){{projectV2{{number url}}}}}}");
        var result = await _apiClient.SendAsync(HttpMethod.Post, "graphql", mutation, ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        { if (CheckGraphQLError(result.Body) is { } gqlError) return gqlError; }
        return OkBrief(result.Body, $"已关闭 Project #{number}");
    }

    // === Alias（本地配置，提示用系统 gh）===

    /// <summary>
    /// 列出别名 — 读写 gh config.yml 中 aliases 部分
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhAliasList, "列出别名(读写 config.yml)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhAliasListAsync(CancellationToken cancellationToken = default) {
        var configPath = GetGhConfigPath(false);
        if (!_fs.FileExists(configPath)) return Ok("（无别名：配置文件不存在）");
        var content = await _fs.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var aliases = ParseYamlSection(content, "aliases");
        if (aliases.Count == 0) return Ok("（无别名）");
        var sb = new StringBuilder(64);
        foreach (var (key, value) in aliases) sb.AppendLine($"{key}: {value}");
        return Ok(sb.ToString().TrimEnd());
    }

    /// <summary>
    /// 设置别名 — 读写 gh config.yml 中 aliases 部分
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhAliasSet, "设置别名(读写 config.yml)", "github")]
    public async Task<ToolResult> GhAliasSetAsync(
        [McpToolParameter("别名名", Required = true)] string alias,
        [McpToolParameter("命令内容", Required = true)] string command,
        [McpToolParameter("是否保存到 shell(可选)", Required = false)] bool? shell = null,
        CancellationToken cancellationToken = default) {
        var configPath = GetGhConfigPath(false);
        if (!_fs.FileExists(configPath)) return Fail($"gh 配置文件不存在: {configPath} — 请用系统 gh CLI 登录: gh auth login");
        var content = await _fs.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var updated = SetYamlSectionValue(content, "aliases", alias, shell == true ? $"!shell {command}" : command);
        await _fs.WriteAllTextAsync(configPath, updated, cancellationToken).ConfigureAwait(false);
        return Ok($"已设置别名 {alias} = {command}");
    }

    /// <summary>
    /// 删除别名 — 读写 gh config.yml 中 aliases 部分
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhAliasDelete, "删除别名(读写 config.yml)", "github")]
    public async Task<ToolResult> GhAliasDeleteAsync(
        [McpToolParameter("别名名", Required = true)] string alias,
        CancellationToken cancellationToken = default) {
        var configPath = GetGhConfigPath(false);
        if (!_fs.FileExists(configPath)) return Fail($"gh 配置文件不存在: {configPath} — 请用系统 gh CLI 登录: gh auth login");
        var content = await _fs.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var updated = DeleteYamlSectionValue(content, "aliases", alias);
        if (updated == content) return Fail($"别名不存在: {alias}");
        await _fs.WriteAllTextAsync(configPath, updated, cancellationToken).ConfigureAwait(false);
        return Ok($"已删除别名 {alias}");
    }

    // === Extension（list 扫描本地目录，install/upgrade/remove 提示用系统 gh）===

    /// <summary>
    /// 列出已安装扩展 — 扫描本地 gh extensions 目录
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionList, "列出已安装扩展(扫描本地目录)", "github", ConcurrencySafe = true)]
    public Task<ToolResult> GhExtensionListAsync(CancellationToken cancellationToken = default) {
        var extDir = GetGhExtensionsPath();
        if (!_fs.DirectoryExists(extDir)) return Task.FromResult(Ok("（无已安装扩展）"));
        var extensions = _fs.EnumerateDirectories(extDir, "gh-*", SearchOption.TopDirectoryOnly).ToList();
        if (extensions.Count == 0) return Task.FromResult(Ok("（无已安装扩展）"));
        var sb = new StringBuilder(64);
        foreach (var dir in extensions) sb.AppendLine(_fs.GetDirectoryName(dir));
        return Task.FromResult(Ok(sb.ToString().TrimEnd()));
    }

    /// <summary>
    /// 获取 gh extensions 目录路径
    /// </summary>
    internal static string GetGhExtensionsPath() {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localAppData) && OperatingSystem.IsWindows()) return Path.Combine(localAppData, "gh", "extensions");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "share", "gh", "extensions");
    }

    /// <summary>
    /// 安装扩展 — git clone 扩展仓库到本地 extensions 目录
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionInstall, "安装扩展(git clone 到本地)", "github")]
    public async Task<ToolResult> GhExtensionInstallAsync(
        [McpToolParameter("扩展名(如 owner/gh-ext)", Required = true)] string extension,
        CancellationToken cancellationToken = default) {
        if (_git is null) return Fail("git 命令执行器未配置（IGitCommandRunner 未注入）");
        var extDir = GetGhExtensionsPath();
        if (!_fs.DirectoryExists(extDir)) _fs.CreateDirectory(extDir);
        var extName = extension.Contains('/') ? extension.Split('/')[1] : extension;
        var targetDir = Path.Combine(extDir, extName);
        if (_fs.DirectoryExists(targetDir)) return Fail($"扩展已存在: {extName}（目录: {targetDir}）— 如需升级请用 extension upgrade");
        var cloneResult = await _git.ExecuteAsync($"clone https://github.com/{extension}.git {extName}", extDir, cancellationToken).ConfigureAwait(false);
        return cloneResult.Success ? Ok($"已安装扩展 {extName}") : Fail($"安装扩展失败: {cloneResult.Error}");
    }

    /// <summary>
    /// 升级扩展 — git pull 更新扩展（extension 为空时升级所有）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionUpgrade, "升级扩展(git pull)", "github")]
    public async Task<ToolResult> GhExtensionUpgradeAsync(
        [McpToolParameter("扩展名(可选,默认全部)", Required = false)] string? extension = null,
        CancellationToken cancellationToken = default) {
        if (_git is null) return Fail("git 命令执行器未配置（IGitCommandRunner 未注入）");
        var extDir = GetGhExtensionsPath();
        if (!_fs.DirectoryExists(extDir)) return Ok("（无已安装扩展）");
        if (!string.IsNullOrWhiteSpace(extension)) {
            var targetDir = Path.Combine(extDir, extension);
            if (!_fs.DirectoryExists(targetDir)) return Fail($"扩展不存在: {extension}");
            var pullResult = await _git.ExecuteAsync("pull", targetDir, cancellationToken).ConfigureAwait(false);
            return pullResult.Success ? Ok($"已升级扩展 {extension}") : Fail($"升级扩展失败: {pullResult.Error}");
        }
        var extensions = _fs.EnumerateDirectories(extDir, "gh-*", SearchOption.TopDirectoryOnly).ToList();
        if (extensions.Count == 0) return Ok("（无已安装扩展）");
        var sb = new StringBuilder(64);
        foreach (var dir in extensions) {
            var name = _fs.GetDirectoryName(dir);
            var pullResult = await _git.ExecuteAsync("pull", dir, cancellationToken).ConfigureAwait(false);
            sb.AppendLine(pullResult.Success ? $"已升级 {name}" : $"升级失败 {name}: {pullResult.Error}");
        }
        return Ok(sb.ToString().TrimEnd());
    }

    /// <summary>
    /// 移除扩展 — 移动到归档目录（AGENTS.md 禁止删除文件）
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhExtensionRemove, "移除扩展(移动到归档目录)", "github")]
    public Task<ToolResult> GhExtensionRemoveAsync(
        [McpToolParameter("扩展名", Required = true)] string extension,
        CancellationToken cancellationToken = default) {
        var extDir = GetGhExtensionsPath();
        var targetDir = Path.Combine(extDir, extension);
        if (!_fs.DirectoryExists(targetDir)) return Task.FromResult(Fail($"扩展不存在: {extension}"));
        var archiveBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), TrashDirectoryCatalog.Name);
        if (!_fs.DirectoryExists(archiveBase)) _fs.CreateDirectory(archiveBase);
        var archivePath = Path.Combine(archiveBase, $"{extension}.{DateTime.Now:yyyyMMddHHmmss}.del");
        _fs.MoveDirectory(targetDir, archivePath);
        return Task.FromResult(Ok($"已移除扩展 {extension}（归档到 {archivePath}）"));
    }

    // === Licenses（第三方许可证）===

    /// <summary>
    /// 查看可用许可证列表 — 调 REST API GET /licenses 获取 SPDX 许可证列表
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhLicenses, "查看可用开源许可证列表(API)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhLicensesAsync(
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_apiClient is null) return Fail("GitHub REST API 客户端未配置(IGitHubApiClient 未注入)");
        var result = await _apiClient.SendAsync(HttpMethod.Get, "licenses", ct: cancellationToken).ConfigureAwait(false);
        if (!result.Success) return Fail(result.Error);
        return Ok(FormatGhOutput(result.Body, common?.Verbosity, common?.JsonFields, SummarizeLicenses, "key,name,spdx_id", common?.Jq, common?.SkipLines, common?.StartLine, "gh_licenses"));
    }

    /// <summary>
    /// 精简许可证列表 JSON — 只保留 key/name/spdx_id，便于浏览
    /// </summary>
    private static string SummarizeLicenses(string json) {
        try {
            var licenses = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.ListLicenseResponse);
            if (licenses is null) return json;
            var sb = new StringBuilder(256);
            foreach (var license in licenses) {
                sb.AppendLine($"{license.Key} | {license.SpdxId} | {license.Name}");
            }
            return sb.ToString().TrimEnd();
        } catch { return json; }
    }
}
