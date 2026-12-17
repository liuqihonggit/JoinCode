namespace McpToolDispatch;

/// <summary>GitHub PR 工具 — pr checks 状态查询。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 查看 PR 的 CI 检查状态 — 调 REST API 获取 check-runs，正确处理 skipping 语义（非失败），支持 required 过滤/watch 轮询/fail-fast
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrChecks, "查看 PR 的 CI 检查状态(支持 required 过滤/watch 轮询/fail-fast)", "github", ConcurrencySafe = true)]
    [ToolAnchors("PR 检查", "CI 状态", "check 结果", "PR 验证")]
    public async Task<ToolResult> GhPrChecksAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("只显示 required checks(可选)", Required = false)] bool? required = null,
        [McpToolParameter("watch 模式轮询直到完成(可选)", Required = false)] bool? watch = null,
        [McpToolParameter("轮询间隔秒数(可选,默认 10)", Required = false)] int? interval = null,
        [McpToolParameter("有失败立即标记(可选)", Required = false)] bool? fail_fast = null,
        [McpToolParameter("最大显示 check 数量(可选,默认全部,pass 最多 5)", Required = false)] int? limit = null,
        [McpToolParameter("兼容参数(默认 false)：check-runs 已不缓存；true 会清掉旧版本残留的缓存 key", Required = false)] bool? refresh = null,
        [McpToolParameter("显示全部 check(含全部 pass,默认 false 时 pass 最多显示 5 个)", Required = false)] bool? all = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            if (watch == true) return await GhPrChecksWatchAsync(client, owner, repoName, pr_number, interval, fail_fast, required, limit, cancellationToken).ConfigureAwait(false);
            return await GhPrChecksCoreAsync(client, owner, repoName, pr_number, fail_fast, required, common?.JsonFields, limit, refresh == true, all == true, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

    /// <summary>
    /// GhPrChecks watch 模式 — 轮询 check-runs 直到全部 completed，用 interval 间隔
    /// </summary>
    private async Task<ToolResult> GhPrChecksWatchAsync(IGitHubApiClient client, string owner, string repoName, string prNumber, int? intervalSec, bool? failFast, bool? required, int? limit, CancellationToken ct) {
        var delay = TimeSpan.FromSeconds(Math.Clamp(intervalSec ?? FeatureFlagCatalog.GetInt("GitHubToolHandlers.PrChecksDefaultIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.MinPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.PrChecksMaxIntervalSeconds")));
        var tracker = GhTimingTracker.CurrentTimer.Value;
        var prevCacheDisabled = tracker?.CacheDisabled ?? false;
        if (tracker is not null) tracker.CacheDisabled = true;
        try {
            for (var i = 0; i < 120; i++) {
                // 每轮强制 evict（双保险：tracker.CacheDisabled 依赖 AsyncLocal 存在，直调/无 tracker 场景由此兜底）
                var checkResult = await GhPrChecksCoreAsync(client, owner, repoName, prNumber, failFast, required, null, limit, forceRefresh: true, all: false, ct).ConfigureAwait(false);
                if (checkResult.IsError) return checkResult;
                var text = checkResult.GetFirstText() ?? "";
                // 汇总行由 Core 唯一构造（"汇总: N 通过, N 失败, N 警告, N 进行中, N 跳过"）——
                // 存量 bug：Contains("进行中")/"失败" 恒真（"0 进行中" 也含该词）导致 watch 永不提前返回、fail-fast 恒触发；
                // 修正为精确子串 ", 0 进行中," / ", 0 失败,"（完成=无进行中，有失败=失败数非 0）
                if (text.Contains(", 0 进行中,", StringComparison.Ordinal)) return checkResult;
                var hasFailure = !text.Contains(", 0 失败,", StringComparison.Ordinal);
                if (failFast == true && hasFailure) return checkResult;
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            return Ok("轮询超时，仍有 checks 进行中");
        } finally {
            if (tracker is not null) tracker.CacheDisabled = prevCacheDisabled;
        }
    }

    /// <summary>
    /// 获取 PR 详情 + GraphQL 模拟字段（statusCheckRollup / autoMergeRequest）。
    /// <para>这两个字段 REST PR 对象里没有：rollup 用 check-runs API 构造（state 映射对齐 GraphQL），
    /// autoMergeRequest 用 GraphQL 查询（REST 的 auto_merge 字段已废弃且恒为 null）。</para>
    /// <para>按需付费：只请求哪个字段就发哪个的补充请求，未请求的字段不产生额外 API 调用。</para>
    /// </summary>
    private async Task<ToolResult> GetPrViewWithRollupAsync(
        IGitHubApiClient client, string owner, string repo, string number, string json_fields, string? jq, CancellationToken ct) {
        var fieldList = json_fields.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var wantsRollup = fieldList.Any(f => string.Equals(f, "statusCheckRollup", StringComparison.OrdinalIgnoreCase));
        var wantsAutoMerge = fieldList.Any(f => string.Equals(f, "autoMergeRequest", StringComparison.OrdinalIgnoreCase));

        var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/pulls/{number}", ct: ct).ConfigureAwait(false);
        if (!prResult.Success) return Fail(prResult.Error);

        List<CheckRunItemResponse> checkRuns = new();
        if (wantsRollup) {
            var (runs, rollupError) = await FetchCheckRunsAsync(client, owner, repo, prResult.Body, ct).ConfigureAwait(false);
            if (rollupError is not null) return Fail(rollupError);
            checkRuns = runs;
        }

        JsonElement autoMerge = default;
        var hasAutoMerge = false;
        if (wantsAutoMerge) {
            var (mergeElement, mergePresent, mergeError) = await FetchAutoMergeAsync(client, owner, repo, number, ct).ConfigureAwait(false);
            if (mergeError is not null) return Fail(mergeError);
            autoMerge = mergeElement;
            hasAutoMerge = mergePresent;
        }

        using var prDoc = JsonDocument.Parse(prResult.Body);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) {
            WriteFilteredPrFields(writer, fieldList, prDoc.RootElement, checkRuns, wantsRollup, wantsAutoMerge, autoMerge, hasAutoMerge);
            writer.WriteEndObject();
            writer.Flush();
        }
        // 这条增强路径自己构造最终 JSON（字段过滤已做），绕过了 FormatGhOutput 的 jq 阶段。
        return Ok(ApplyJqToJson(Encoding.UTF8.GetString(buffer.WrittenSpan), jq));
    }

    private async Task<(List<CheckRunItemResponse> Runs, string? Error)> FetchCheckRunsAsync(
        IGitHubApiClient client, string owner, string repo, string prBody, CancellationToken ct) {
        string? headSha;
        try {
            var prDetail = JsonSerializer.Deserialize(prBody, GitHubApiJsonContext.Safe.PrDetailResponse);
            headSha = prDetail?.Head?.Sha;
        } catch (Exception ex) { return (new(), $"解析 PR head sha 失败: {ex.Message}"); }
        if (string.IsNullOrEmpty(headSha)) return (new(), "无法从 PR 响应中解析 head.sha");

        var checksResult = await client.SendAsync(
            HttpMethod.Get,
            $"repos/{owner}/{repo}/commits/{headSha}/check-runs",
            query: new Dictionary<string, string> { ["per_page"] = "100" },
            paginate: true,
            ct: ct).ConfigureAwait(false);
        if (!checksResult.Success) return (new(), checksResult.Error);
        try {
            var checksResp = JsonSerializer.Deserialize(checksResult.Body, GitHubApiJsonContext.Safe.CheckRunListResponse);
            return (checksResp?.CheckRuns ?? new(), null);
        } catch (Exception ex) { return (new(), $"解析 check-runs 失败: {ex.Message}"); }
    }

    private async Task<(JsonElement AutoMerge, bool HasAutoMerge, string? Error)> FetchAutoMergeAsync(
        IGitHubApiClient client, string owner, string repo, string number, CancellationToken ct) {
        // autoMergeRequest 只能走 GraphQL：REST 的 auto_merge 字段 GitHub 已废弃
        var (nodeId, nodeErr) = await GetPrNodeIdAsync(client, owner, repo, number, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(nodeId)) return (default, false, nodeErr ?? "无法获取 PR node_id");

        var graphqlBody = $$"""{"query":"query { node(id: \"{{nodeId}}\") { ... on PullRequest { autoMergeRequest { enabledAt mergeMethod } } } }"}""";
        var gqlResult = await client.SendAsync(HttpMethod.Post, "graphql", graphqlBody, ct: ct).ConfigureAwait(false);
        if (!gqlResult.Success) return (default, false, gqlResult.Error);
        { var gqlErr = TryExtractGraphQLError(gqlResult.Body); if (gqlErr is not null) return (default, false, gqlErr); }
        try {
            using var gqlDoc = JsonDocument.Parse(gqlResult.Body);
            var node = gqlDoc.RootElement.GetProperty("data").GetProperty("node");
            var autoMerge = node.GetProperty("autoMergeRequest").Clone();
            return (autoMerge, autoMerge.ValueKind == JsonValueKind.Object, null);
        } catch (Exception ex) { return (default, false, $"解析 autoMergeRequest 失败: {ex.Message}"); }
    }

    private static void WriteFilteredPrFields(
        Utf8JsonWriter writer, string[] fieldList, JsonElement prRoot, List<CheckRunItemResponse> checkRuns,
        bool wantsRollup, bool wantsAutoMerge, JsonElement autoMerge, bool hasAutoMerge) {
        writer.WriteStartObject();
        foreach (var field in fieldList) {
            if (string.Equals(field, "statusCheckRollup", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(field, "autoMergeRequest", StringComparison.OrdinalIgnoreCase)) continue;
            if (field.Equals("state", StringComparison.OrdinalIgnoreCase) && IsMergedPr(prRoot)) {
                writer.WritePropertyName(field);
                writer.WriteStringValue("MERGED");
                continue;
            }
            if (prRoot.TryGetProperty(field, out var value)) {
                writer.WritePropertyName(field);
                value.WriteTo(writer);
            }
        }
        if (wantsRollup) WriteCheckRuns(writer, checkRuns);
        if (wantsAutoMerge) {
            writer.WritePropertyName("autoMergeRequest");
            if (hasAutoMerge) autoMerge.WriteTo(writer);
            else writer.WriteNullValue();  // 没开 auto-merge：对齐 GraphQL 返回 null，而不是 {}
        }
    }

    private static void WriteCheckRuns(Utf8JsonWriter writer, List<CheckRunItemResponse> checkRuns) {
        writer.WritePropertyName("statusCheckRollup");
        writer.WriteStartArray();
        foreach (var run in checkRuns) {
            writer.WriteStartObject();
            writer.WriteString("name", run.Name);
            writer.WriteString("state", MapCheckRollupState(run.Status, run.Conclusion));
            if (run.Status is not null) writer.WriteString("status", run.Status);
            if (run.Conclusion is not null) writer.WriteString("conclusion", run.Conclusion);
            if (run.StartedAt is not null) writer.WriteString("startedAt", run.StartedAt);
            if (run.CompletedAt is not null) writer.WriteString("completedAt", run.CompletedAt);
            if (run.DetailsUrl is not null) writer.WriteString("detailsUrl", run.DetailsUrl);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    /// <summary>映射 check-run status+conclusion 为 GraphQL state(PENDING/SUCCESS/FAILURE/NEUTRAL)</summary>
    private static string MapCheckRollupState(string? status, string? conclusion) {
        if (status != "completed") return "PENDING";
        return conclusion switch {
            "success" => "SUCCESS",
            "failure" or "timed_out" or "cancelled" => "FAILURE",
            "skipped" or "neutral" => "NEUTRAL",
            _ => "PENDING"
        };
    }

    /// <summary>
    /// GhPrChecks 核心逻辑 — 调 REST API 获取 check-runs,正确处理 skipping 语义(非失败),支持 required 过滤和 fail-fast 标记
    /// </summary>

    private async Task<ToolResult> GhPrChecksCoreAsync(IGitHubApiClient client, string owner, string repoName, string prNumber, bool? failFast, bool? required, string? json_fields, int? limit, bool forceRefresh = false, bool all = false, CancellationToken ct = default) {
        var number = ParseNumberFromRef(prNumber);
        if (forceRefresh && _cacheService is { } cache)
            await cache.EvictApiAsync($"repos/{owner}/{repoName}/pulls/{number}", null, ct).ConfigureAwait(false);

        var (headSha, headRef, headError) = await FetchPrHeadAsync(client, owner, repoName, number, ct).ConfigureAwait(false);
        if (headError is not null) return Fail(headError);
        if (headSha is null) return Fail("无法从 PR 响应中解析 head.sha");

        if (forceRefresh && _cacheService is { } checksCache)
            await checksCache.EvictApiAsync($"repos/{owner}/{repoName}/commits/{headSha}/check-runs",
                new Dictionary<string, string> { ["per_page"] = "100" }, ct).ConfigureAwait(false);

        var checksResult = await client.SendAsync(
            HttpMethod.Get,
            $"repos/{owner}/{repoName}/commits/{headSha}/check-runs",
            query: new Dictionary<string, string> { ["per_page"] = "100" },
            paginate: true,
            ct: ct).ConfigureAwait(false);
        if (!checksResult.Success) return Fail(checksResult.Error);

        if (!string.IsNullOrEmpty(json_fields))
            return Ok(FilterCheckRunFields(checksResult.Body, json_fields));

        var requiredContexts = required == true && !string.IsNullOrEmpty(headRef)
            ? await GetRequiredStatusChecksAsync(client, owner, repoName, headRef, ct).ConfigureAwait(false)
            : null;

        var (checks, severityCounts, parseError) = ParseCheckRuns(checksResult.Body, requiredContexts);
        if (parseError is not null) return Fail(parseError);
        return Ok(BuildChecksSummary(checks, severityCounts, failFast, all, limit, prNumber, headRef));
    }

    /// <summary>获取 PR head sha/ref — 解析 PR detail 响应。返回 Error 保留原始失败原因(网络/404/认证/解析)</summary>
    private static async Task<(string? Sha, string? Ref, string? Error)> FetchPrHeadAsync(IGitHubApiClient client, string owner, string repoName, string number, CancellationToken ct) {
        var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls/{number}", ct: ct).ConfigureAwait(false);
        if (!prResult.Success) return (null, null, EnrichApiError(prResult.Error, "gh_pr_checks", $"repos/{owner}/{repoName}/pulls/{number}"));
        try {
            var prDetail = JsonSerializer.Deserialize(prResult.Body, GitHubApiJsonContext.Safe.PrDetailResponse);
            return (prDetail?.Head?.Sha, prDetail?.Head?.Ref, null);
        } catch (Exception ex) { return (null, null, $"解析 PR head sha 失败: {ex.Message}"); }
    }

    /// <summary>解析 check-runs 响应为 (name, severity) 列表 + 严重度计数。解析失败返回 Error 而非静默空列表</summary>
    private static (List<(string name, CiJobSeverity severity)> Checks, Dictionary<CiJobSeverity, int> Counts, string? Error) ParseCheckRuns(string body, HashSet<string>? requiredContexts) {
        var checks = new List<(string, CiJobSeverity)>();
        var counts = new Dictionary<CiJobSeverity, int>();
        try {
            var resp = JsonSerializer.Deserialize(body, GitHubApiJsonContext.Safe.CheckRunListResponse);
            if (resp is null) return (checks, counts, null);
            foreach (var run in resp.CheckRuns) {
                if (requiredContexts is not null && !requiredContexts.Contains(run.Name)) continue;
                var severity = CiJobSeverityExtensions.FromConclusion(run.Conclusion, run.Status);
                checks.Add((run.Name, severity));
                counts[severity] = counts.GetValueOrDefault(severity) + 1;
            }
        } catch (Exception ex) { return (checks, counts, $"解析 check-runs 失败: {ex.Message}"); }
        return (checks, counts, null);
    }

    /// <summary>构建 check 汇总输出 — 汇总前置+异常置顶+pass 截断+排障引导</summary>
    private static string BuildChecksSummary(List<(string name, CiJobSeverity severity)> checks, Dictionary<CiJobSeverity, int> counts, bool? failFast, bool all, int? limit, string prNumber, string? headRef) {
        var failCount = counts.GetValueOrDefault(CiJobSeverity.Failure) + counts.GetValueOrDefault(CiJobSeverity.TimedOut) + counts.GetValueOrDefault(CiJobSeverity.Cancelled);
        var warnCount = counts.GetValueOrDefault(CiJobSeverity.Warning);
        var pendingCount = counts.GetValueOrDefault(CiJobSeverity.Pending);
        var skipCount = counts.GetValueOrDefault(CiJobSeverity.Skipped);
        var passCount = counts.GetValueOrDefault(CiJobSeverity.Success);

        var sb = new StringBuilder();
        sb.Append($"汇总: {passCount} 通过, {failCount} 失败, {warnCount} 警告, {pendingCount} 进行中, {skipCount} 跳过(依赖链跳过,非失败)");
        if (failFast == true && failCount > 0) sb.Append("\n⚠ fail-fast: 检测到失败");

        var effectiveMaxPass = all ? int.MaxValue : 5;
        var maxLimit = limit is > 0 ? limit.Value : int.MaxValue;
        var ordered = checks.OrderBy(c => c.severity.SortKey()).ThenBy(c => c.name).ToList();

        var (displayedPass, displayedTotal, omittedByLimit) = RenderOrderedChecks(sb, ordered, effectiveMaxPass, maxLimit);

        // 两种省略要分开报：pass 超上限（默认 5 个）是省流量的压缩，不是 limit 截断。
        // 之前共用一个计数器，输出会变成"另有 24 个 check 未列出(limit=2147483647)"—— limit 根本没设过。
        if (omittedByLimit > 0)
            sb.Append($"\n… 另有 {omittedByLimit} 个 check 未列出(limit={maxLimit})");
        var omittedPass = passCount - displayedPass;
        if (omittedPass > 0)
            sb.Append(all ? $"\n… 另有 {omittedPass} 个 pass 未列出" : $"\n… 另有 {omittedPass} 个 pass 未列出(用 --all 展开)");

        if (failCount > 0 && !string.IsNullOrEmpty(headRef))
            sb.Append($"\n\n💡 排障建议:\njcc gh run list --branch {headRef} --limit 1  → 找到最新 run ID\njcc gh run view <run_id> --log_failed  → 直接拉失败步骤日志(智能定位错误行)");
        if (pendingCount > 0 && failCount == 0)
            sb.Append($"\n\n⏳ {pendingCount} 个 check 仍在运行,建议过 30s 后直接再查: jcc gh pr checks {prNumber}");
        return sb.ToString();
    }

    /// <summary>渲染排序后的 check 列表 — 返回 (displayedPass, displayedTotal, omittedByLimit)</summary>
    /// <para>pass 超过默认展示上限的条目**不计入** omittedByLimit 就 continue —— 它们是省流量的压缩，
    /// 不是 --limit 截断。混用一个计数器会输出「另有 N 个 check 未列出(limit=2147483647)」，
    /// 而那个 limit 根本没设过（limit 未传时取 int.MaxValue）。</para>
    /// <para>omittedByLimit 只统计被 --limit 截掉的；pass 超默认上限的省略不计入它，
    /// 由调用方用 passCount - displayedPass 汇总（两者文案不同，混用一个计数器会输出假 limit）。</para>
    private static (int Pass, int Total, int OmittedByLimit) RenderOrderedChecks(StringBuilder sb, List<(string name, CiJobSeverity severity)> ordered, int effectiveMaxPass, int maxLimit) {
        var displayedPass = 0;
        var displayedTotal = 0;
        var omittedByLimit = 0;
        foreach (var (name, severity) in ordered) {
            if (displayedTotal >= maxLimit) { omittedByLimit++; continue; }
            if (severity == CiJobSeverity.Success && displayedPass >= effectiveMaxPass) continue;  // pass 压缩，不属 limit 截断
            sb.Append($"\n{name}\t{severity.ToDisplayShort()}");
            displayedTotal++;
            if (severity == CiJobSeverity.Success) displayedPass++;
        }
        return (displayedPass, displayedTotal, omittedByLimit);
    }

    /// <summary>
    /// 过滤 check-runs 响应字段 — 支持 state 映射(status+conclusion→state),对齐 GraphQL statusCheckRollup。
    /// <para>check-runs API 返回 status/conclusion 而非 state,用户传 --json_fields name,state 时需映射。</para>
    /// <para>workflow_job_id/job_id 从 details_url 解析(缺陷2: check-runs API 无此字段)</para>
    /// </summary>
    private static string FilterCheckRunFields(string json, string fields) {
        var fieldSet = new HashSet<string>(fields.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        try {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("check_runs", out var runs)) return "[]";
            var objects = runs.EnumerateArray().Select(run =>
                $"{{{string.Join(",", fieldSet.Select(f => $"\"{f}\":{ResolveCheckRunFieldJson(f, run)}"))}}}");
            return $"[{string.Join(",", objects)}]";
        } catch (JsonException) {
            return "[]";
        }
    }

    /// <summary>解析 check-run 单个字段为 JSON 片段 — state 映射/job_id 提取/普通字段透传</summary>
    private static string ResolveCheckRunFieldJson(string field, JsonElement run) {
        if (string.Equals(field, "state", StringComparison.OrdinalIgnoreCase)) {
            var status = run.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
            var conclusion = run.TryGetProperty("conclusion", out var c) ? c.GetString() ?? "" : "";
            return $"\"{MapCheckState(status, conclusion)}\"";
        }
        if (string.Equals(field, "workflow_job_id", StringComparison.OrdinalIgnoreCase)
            || string.Equals(field, "job_id", StringComparison.OrdinalIgnoreCase))
            return ExtractJobIdFromDetailsUrl(run) is { } jobId ? $"\"{jobId}\"" : "null";
        return run.TryGetProperty(field, out var value) ? value.GetRawText() : "null";
    }

    /// <summary>从 check-run 的 details_url 解析 job ID — URL 格式: .../runs/{runId}/jobs/{jobId}</summary>
    private static string? ExtractJobIdFromDetailsUrl(JsonElement run) {
        if (!run.TryGetProperty("details_url", out var urlProp)) return null;
        var url = urlProp.GetString();
        if (string.IsNullOrEmpty(url)) return null;
        // GitHub Actions URL 用 /job/ (单数) 或 /jobs/ (复数)
        var jobIdx = url.LastIndexOf("/job/", StringComparison.OrdinalIgnoreCase);
        if (jobIdx < 0) jobIdx = url.LastIndexOf("/jobs/", StringComparison.OrdinalIgnoreCase);
        if (jobIdx < 0) return null;
        var start = jobIdx + "/job/".Length;
        var sb = new StringBuilder(16);
        for (var i = start; i < url.Length && char.IsDigit(url[i]); i++)
            sb.Append(url[i]);
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// <summary>映射 check status+conclusion → state(对齐 GraphQL: PENDING/SUCCESS/FAILURE/NEUTRAL) — 委托 CiJobSeverity 统一映射</summary>
    private static string MapCheckState(string status, string conclusion)
        => CiJobSeverityExtensions.FromConclusion(conclusion, status).ToGraphQLState();

    /// <summary>
    /// 获取分支保护规则的 required_status_checks — required 过滤用，保护规则不存在(404)时返回 null(降级显示全部)
    /// </summary>
    private async Task<HashSet<string>?> GetRequiredStatusChecksAsync(IGitHubApiClient client, string owner, string repo, string branch, CancellationToken ct) {
        var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/branches/{branch}/protection/required_status_checks", ct: ct).ConfigureAwait(false);
        if (!result.Success) return null;
        try {
            var resp = JsonSerializer.Deserialize(result.Body, GitHubApiJsonContext.Safe.RequiredStatusChecksResponse);
            if (resp is not null && resp.Contexts.Count > 0)
                return new HashSet<string>(resp.Contexts, StringComparer.Ordinal);
        } catch (Exception ex) { _logger?.LogDebug(ex, "解析 required_status_checks 失败"); }
        return null;
    }
}
