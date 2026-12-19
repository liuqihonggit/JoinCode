namespace McpToolDispatch;

/// <summary>GitHub PR 工具 — pr wait 等待。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 等待 PR 所有 CI checks 完成 — 指数退避轮询 check-runs 直到全部 completed,通过 onProgress 报告进度
    /// <para>替代 LLM 的 sleep+gh_pr_checks 轮询模式:工具内部阻塞,一次往返拿到最终结果</para>
    /// <para>信号模型:轮询发现全部 completed 触发返回(唤醒 LLM)</para>
    /// <para>指数退避:初始 5s ×1.5 每次,上限 60s,默认超时 30 分钟</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhPrWait, "等待 PR 所有 CI checks 完成(指数退避轮询+进度回调,完成才返回;fail_fast=运行中 job 失败立即拉日志返回)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhPrWaitAsync(
        [McpToolParameter(WellKnownParam.PrNumber)] string pr_number,
        [McpToolParameter("超时秒数(默认 1800=30分钟)", Required = false)] int? timeout_seconds = null,
        [McpToolParameter("初始轮询间隔秒数(默认 5,指数退避×1.5上限60s)", Required = false)] int? poll_interval_seconds = null,
        [McpToolParameter("fail_fast=true 轮询 jobs 级别,发现 job failure 立即拉日志返回(不等所有 checks 完成)", Required = false)] bool? fail_fast = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default,
        ToolProgressCallback? onProgress = null)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, (client, owner, repoName)
            => GhPrWaitCoreAsync(client, owner, repoName, pr_number, timeout_seconds, poll_interval_seconds, fail_fast == true, common?.WorkingDir, cancellationToken, onProgress)).ConfigureAwait(false);

    /// <summary>
    /// GhPrWait 核心逻辑 — 指数退避轮询 check-runs 直到全部 completed,失败时下载日志到磁盘
    /// </summary>
    private Task<ToolResult> GhPrWaitCoreAsync(IGitHubApiClient client, string owner, string repoName, string prNumber, int? timeoutSeconds, int? pollIntervalSeconds, bool failFast, string? workingDir, CancellationToken ct, ToolProgressCallback? onProgress) {
        var number = ParseNumberFromRef(prNumber);
        return WithCacheDisabledAsync(() => GhPrWaitCoreInnerAsync(client, owner, repoName, number, timeoutSeconds, pollIntervalSeconds, failFast, workingDir, ct, onProgress));
    }

    private async Task<ToolResult> GhPrWaitCoreInnerAsync(IGitHubApiClient client, string owner, string repoName, string number, int? timeoutSeconds, int? pollIntervalSeconds, bool failFast, string? workingDir, CancellationToken ct, ToolProgressCallback? onProgress) {
        var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls/{number}", ct: ct).ConfigureAwait(false);
        if (!prResult.Success) return FailFromResponse(prResult);
        string? headSha;
        try {
            var prDetail = JsonSerializer.Deserialize(prResult.Body, GitHubApiJsonContext.Safe.PrDetailResponse);
            headSha = prDetail?.Head?.Sha;
        } catch (Exception ex) { return Fail($"解析 PR head sha 失败: {ex.Message}"); }
        if (string.IsNullOrEmpty(headSha)) return Fail("无法从 PR 响应中解析 head.sha");
        var timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds ?? FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitDefaultTimeoutSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.MinPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitMaxTimeoutSeconds")));
        var initialInterval = TimeSpan.FromSeconds(Math.Clamp(pollIntervalSeconds ?? FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitDefaultPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.MinPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitMaxPollIntervalSeconds")));

        if (failFast) {
            var (runId, resolveError) = await ResolveRunIdFromHeadShaOrFailAsync(client, owner, repoName, headSha, ct).ConfigureAwait(false);
            if (resolveError is not null) return resolveError;
            if (runId is null) return Fail($"PR #{number} 未找到对应的 Actions run(head_sha={headSha})");
            return await GhRunWaitFailFastAsync(client, owner, repoName, runId, timeout, timeout, initialInterval, workingDir, ct, onProgress).ConfigureAwait(false);
        }

        var waitResult = await GitHubRunPoller.WaitForPrChecksCompletionAsync(
            client, owner, repoName, headSha, number, timeout, initialInterval,
            onProgress, "gh_pr_wait", ct).ConfigureAwait(false);
        if (waitResult.Outcome == RunWaitOutcome.Error)
            return Fail(waitResult.Error ?? "轮询失败");
        if (waitResult.Outcome == RunWaitOutcome.Timeout)
            return Ok(
                $"汇总: {waitResult.Summary}\n轮询次数: {waitResult.PollCount}, 耗时: {waitResult.ElapsedMs / 1000}s",
                $"⚠ PR #{number} 等待超时({timeout.TotalSeconds:F0}s),仍有 checks 进行中。用 gh_pr_checks {number} 手动查看,或增大 timeout_seconds");
        var summaryText = $"汇总: {waitResult.Summary}\n轮询次数: {waitResult.PollCount}, 耗时: {waitResult.ElapsedMs / 1000}s";
        if (waitResult.FailCount == 0)
            return Ok(summaryText, $"PR #{number} 所有 CI checks 已完成 ✅");
        var (failedRunIds, failedError) = await GetFailedPrRunIdsAsync(client, owner, repoName, headSha, ct).ConfigureAwait(false);
        var runList = failedRunIds.Count > 0 ? string.Join(", ", failedRunIds) : failedError ?? "无(可能是第三方 CI)";
        var logBundle = new StringBuilder();
        foreach (var failedRunId in failedRunIds.Take(2)) {
            // DSG064 P8：PR 失败 checks 对应的失败 run 同样默认并行落盘日志（最多展开 2 个 run）。
            logBundle.Append(await BuildCiFailureLogsSectionAsync(owner, repoName, failedRunId, workingDir, null, ct).ConfigureAwait(false));
        }
        return Ok(summaryText + $"\n\n❌ 失败 runs: {runList}{logBundle}\n\n💡 用 gh run view <run_id> --log --filter failed 从 LSM 缓存读日志(--refresh 强制刷新)", $"PR #{number} CI checks 已完成(有 {waitResult.FailCount} 个失败) ❌");
    }

    /// <summary>
    /// 查 PR 对应失败 Actions run 的 ID 列表 — 用 head_sha 查 actions/runs,筛选 conclusion=failure 的 run
    /// <para>日志不下载到磁盘,AI 用 gh run view --log 从 LSM 缓存读(见 persistence-reuse-lsm-tree)</para>
    /// </summary>
    private async Task<(List<string> Ids, string? Error)> GetFailedPrRunIdsAsync(
        IGitHubApiClient client, string owner, string repo, string headSha, CancellationToken ct) {
        var runsResult = await client.SendAsync(
            HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs",
            query: new Dictionary<string, string> { ["head_sha"] = headSha },
            ct: ct).ConfigureAwait(false);
        if (!runsResult.Success) return ([], $"查询 Actions runs 失败: {runsResult.Error}");

        List<string> failedRunIds;
        try {
            var runsResp = JsonSerializer.Deserialize(runsResult.Body, GitHubApiJsonContext.Safe.WorkflowRunListResponse);
            failedRunIds = [];
            if (runsResp is not null && runsResp.WorkflowRuns is not null) {
                foreach (var r in runsResp.WorkflowRuns) {
                    if (r.Conclusion != "failure") continue;
                    if (r.Id.Value > 0) failedRunIds.Add(r.Id.Value.ToString());
                }
            }
        } catch (Exception ex) {
            return ([], $"解析 runs 响应失败: {ex.Message}");
        }

        return (failedRunIds, null);
    }
}
