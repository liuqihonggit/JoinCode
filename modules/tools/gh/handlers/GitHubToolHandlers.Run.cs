namespace McpToolDispatch;

/// <summary>GitHub Actions Run 工具 — run 列表。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 列出 Actions Run — 支持状态/分支/事件/工作流/用户/commit/创建时间过滤，发现失败 run 时附排障步骤提示
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRunList, "列出 Actions Run(支持状态/分支/事件/工作流/用户/commit/创建时间过滤)", "github", ConcurrencySafe = true)]
    [ToolAnchors("CI 列表", "run 列表", "workflow 运行", "Actions 历史")]
    public async Task<ToolResult> GhRunListAsync(
        [McpToolParameter(WellKnownParam.Limit, DefaultValue = "20")] int? limit = null,
        [McpToolParameter("状态过滤(queued/in_progress/completed,可选)", Required = false)] string? status = null,
        [McpToolParameter("分支过滤(可选)", Required = false)] string? branch = null,
        [McpToolParameter("事件过滤(可选,如 push/pull_request/schedule)", Required = false)] string? event_type = null,
        [McpToolParameter("工作流名或 ID(可选,如 ci.yml)", Required = false)] string? workflow = null,
        [McpToolParameter("触发者过滤(可选)", Required = false)] string? user = null,
        [McpToolParameter("commit SHA 过滤(可选)", Required = false)] string? commit = null,
        [McpToolParameter("创建时间过滤(可选,如 >2026-01-01)", Required = false)] string? created = null,
        [McpToolParameter("强制刷新缓存(兼容参数,run list 直接调 API 无缓存,传入即忽略)", Required = false)] bool? refresh = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var query = new Dictionary<string, string> { ["per_page"] = (limit ?? 20).ToString() };
            if (!string.IsNullOrWhiteSpace(status)) query["status"] = status;
            if (!string.IsNullOrWhiteSpace(branch)) query["branch"] = branch;
            if (!string.IsNullOrWhiteSpace(event_type)) query["event"] = event_type;
            if (!string.IsNullOrWhiteSpace(user)) query["actor"] = user;
            if (!string.IsNullOrWhiteSpace(commit)) query["head_sha"] = commit;
            if (!string.IsNullOrWhiteSpace(created)) query["created"] = created;
            var workflowPath = workflow;
            if (!string.IsNullOrWhiteSpace(workflowPath)) {
                workflowPath = await ResolveWorkflowIdentifierAsync(client, owner, repoName, workflowPath, cancellationToken).ConfigureAwait(false);
            }
            var basePath = string.IsNullOrWhiteSpace(workflowPath)
                ? $"repos/{owner}/{repoName}/actions/runs"
                : $"repos/{owner}/{repoName}/actions/workflows/{workflowPath}/runs";
            var result = await client.SendAsync(HttpMethod.Get, basePath, query: query, ct: cancellationToken).ConfigureAwait(false);
            if (!result.Success) return Fail(BuildRunListErrorHint(result, workflow));
            var effectiveVerbosity = common?.Verbosity ?? GetVerbosityFromEnv();
            if (!string.IsNullOrEmpty(common?.Jq)) {
                var jqOutput = EvaluateJqOrThrow(result.Body, common.Jq);
                return Ok(ApplyPaginationAndTruncation(jqOutput, common?.SkipLines, common?.StartLine, "gh_run_list", _compactLinePrefix, addLineNumbers: false));
            }
            if (!string.IsNullOrEmpty(common?.JsonFields)) {
                var filtered = FilterJsonFields(result.Body, common.JsonFields);
                if (filtered is "[]" or "{}")
                    return Ok(filtered + "\n\n⚠️ 返回空: 可能原因: ① 字段名不匹配(用 verbosity=2 查看完整字段) ② 该 run 无此字段");
                return Ok(ApplyPaginationAndTruncation(filtered, common?.SkipLines, common?.StartLine, "gh_run_list", _compactLinePrefix, addLineNumbers: false));
            }
            var hasFailure = result.Body.Contains("\"conclusion\":\"failure\"", StringComparison.OrdinalIgnoreCase);
            var failureHint = hasFailure ? await BuildDynamicFailureHintAsync(client, owner, repoName, result.Body, cancellationToken).ConfigureAwait(false) : "";
            var zeroHint = HasZeroTotalCount(result.Body)
                ? BuildZeroRunHint(status, branch, event_type, workflow, user, commit, created)
                : "";
            var formattedOutput = effectiveVerbosity switch {
                2 => result.Body + failureHint + zeroHint,
                1 => GitHubRunListSummarizer.SummarizeRunList(result.Body) + failureHint + zeroHint,
                _ => GitHubRunListSummarizer.SummarizeRunListBrief(result.Body) + failureHint + zeroHint
            };
            return Ok(ApplyPaginationAndTruncation(formattedOutput, common?.SkipLines, common?.StartLine, "gh_run_list", _compactLinePrefix, addLineNumbers: false));
        }).ConfigureAwait(false);

    /// <summary>响应 total_count==0 — 用于 0 结果时追加上下文, 避免"静默空"。</summary>
    private static bool HasZeroTotalCount(string body) {
        try {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("total_count", out var tc)
                && tc.TryGetInt32(out var count)
                && count == 0;
        } catch (JsonException) {
            return false;
        }
    }

    /// <summary>
    /// 0 结果引导 — 回显生效过滤 + 可用 event 值 + 去掉过滤的退路。
    /// <para>实证: github API 对不匹配任何 run 的 event 值不报错只返回空集, 静默空会误导排障方向。</para>
    /// </summary>
    private static string BuildZeroRunHint(
        string? status, string? branch, string? eventType, string? workflow, string? user, string? commit, string? created) {
        var applied = new List<string>(7);
        if (!string.IsNullOrWhiteSpace(status)) applied.Add($"status={status}");
        if (!string.IsNullOrWhiteSpace(branch)) applied.Add($"branch={branch}");
        if (!string.IsNullOrWhiteSpace(eventType)) applied.Add($"event={eventType}");
        if (!string.IsNullOrWhiteSpace(workflow)) applied.Add($"workflow={workflow}");
        if (!string.IsNullOrWhiteSpace(user)) applied.Add($"user={user}");
        if (!string.IsNullOrWhiteSpace(commit)) applied.Add($"commit={commit}");
        if (!string.IsNullOrWhiteSpace(created)) applied.Add($"created={created}");
        if (applied.Count == 0) return "";
        return $"""

            ⚠️ 0 个 run — 生效过滤: {string.Join(", ", applied)}
            可用 event 值: push | pull_request | pull_request_target | schedule | workflow_dispatch | workflow_call | merge_group | release | issues | discussion
            提示: 0 结果常见原因: ① event 与仓库真实触发方式不符(如仓库只在 pull_request 上跑) ② 过滤组合过窄
            可先去掉过滤确认基线: jcc gh run list --limit 5
            """;
    }


    /// <summary>
    /// 构建 run list 错误提示 — 404/Not Found 时给出可能原因和引导（缺陷5）
    /// </summary>
    private static string BuildRunListErrorHint(GitHubApiResponse result, string? workflow) {
        var baseHint = result.StatusCode == 404
            ? "404 Not Found — 可能原因:"
              + (string.IsNullOrWhiteSpace(workflow) ? "" : $" ① 工作流 '{workflow}' 不匹配。GitHub API 要求文件名(如 ci-daily.yml)或数字 ID,不是显示名称。用 gh workflow list 查看可用工作流及其 path 列")
              + " ② 当前目录不是 git 仓库根目录 ③ 仓库不存在或无权限"
            : result.Error;
        return baseHint;
    }

    /// <summary>
    /// 解析工作流标识 — 宽容接受显示名称(name 字段),自动查找对应文件名(path)
    /// <para>GitHub API 端点 .../actions/workflows/{workflow}/runs 中 {workflow} 必须是文件名或数字 ID,
    /// 不是显示名称。AI 常用显示名称(如 "CI Daily - Uncovered Tests"),此方法自动解析为文件名(如 ci-daily-uncovered.yml)。</para>
    /// <para>解析策略: ① 数字/以 .yml/.yaml 结尾 → 直接返回 ② 否则查工作流列表匹配 name 字段 → 返回 path ③ 匹配不到 → 返回原值(让 API 404 + 错误提示引导)</para>
    /// </summary>
    private async Task<string> ResolveWorkflowIdentifierAsync(IGitHubApiClient client, string owner, string repoName, string workflow, CancellationToken ct) {
        // 数字 ID 或文件名 → 直接返回
        if (workflow.All(char.IsDigit) || workflow.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || workflow.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            return workflow;

        // 尝试当作显示名称,查工作流列表匹配
        var listResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/workflows",
            query: new Dictionary<string, string> { ["per_page"] = "100" }, ct: ct).ConfigureAwait(false);
        if (!listResult.Success) return workflow;

        try {
            using var doc = JsonDocument.Parse(listResult.Body);
            if (!doc.RootElement.TryGetProperty("workflows", out var workflows)) return workflow;
            foreach (var wf in workflows.EnumerateArray()) {
                if (!wf.TryGetProperty("name", out var nameEl) || !string.Equals(nameEl.GetString(), workflow, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!wf.TryGetProperty("path", out var pathEl))
                    continue;
                var path = pathEl.GetString();
                if (string.IsNullOrEmpty(path))
                    continue;
                var fileName = path.Contains('/') ? path[(path.LastIndexOf('/') + 1)..] : path;
                _logger?.LogDebug("工作流显示名称 '{DisplayName}' 解析为文件名 '{FileName}'", workflow, fileName);
                return fileName;
            }
        } catch (JsonException ex) { _logger?.LogWarning(ex, "解析工作流列表失败"); }

        return workflow;
    }
}
