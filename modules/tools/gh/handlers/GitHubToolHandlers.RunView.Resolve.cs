namespace McpToolDispatch;

public partial class GitHubToolHandlers {
    /// <summary>
    /// 解析 run_id — 宽容接受 run number(短数字)自动查找对应 run id（缺陷3）
    /// <para>真实 run id(纯数字且长度达到策略阈值)直接放行，不再预发 GET 校验(每次省 1 个 API RTT)；
    /// 不存在时由下游端点 404 透传(见 TryGetOrFetchJobsAsync)。</para>
    /// <para>短数字/非数字: 先尝试直接查询，404 且为短数字时按 run_number 搜索。</para>
    /// </summary>
    private async Task<(string? RunId, ToolResult? Error)> ResolveRunIdAsync(IGitHubApiClient client, string owner, string repoName, string runId, CancellationToken ct) {
        if (IsConcreteRunId(runId)) return (runId, null);

        // 短数字/非数字: 先尝试直接用 run_id 查询(短数字可能是 run number,404 后回退搜索)
        var direct = await SendResolveWithTransientRetryAsync(client, HttpMethod.Get,
            $"repos/{owner}/{repoName}/actions/runs/{runId}", null, ct).ConfigureAwait(false);
        if (direct.Success) return (runId, null);
        if (direct.StatusCode == 0) return (null, FailFromResponse(direct));
        // 401/403/500 等真实 HTTP 错误必须透传原文，不能吞成"run 不存在"误导排查（FIX011）；
        // 瞬态/限流状态码经 FailFromResponse 带结构化错误码，交给托管层决定是否重试（DSG064）。
        if (direct.StatusCode != 404) return (null, FailFromResponse(direct));

        // 404 且 run_id 是短数字(看起来像 run number)时,按 run_number 搜索
        if (!IsLikelyRunNumber(runId)) return (null, null);

        var listResult = await SendResolveWithTransientRetryAsync(client, HttpMethod.Get,
            $"repos/{owner}/{repoName}/actions/runs",
            new Dictionary<string, string> { ["per_page"] = "100" }, ct).ConfigureAwait(false);
        if (!listResult.Success) return (null, FailFromResponse(listResult));

        return (FindRunIdByNumber(listResult.Body, runId, _logger), null);
    }

    /// <summary>具体 run id 判定 — 纯数字且长度达到策略阈值(run id 为 10-11 位长数字,run number 是短数字)</summary>
    private static bool IsConcreteRunId(string runId)
        => runId.Length >= GhLogPipelinePolicy.Default.ResolveDirectIdMinDigits && runId.All(char.IsDigit);

    /// <summary>
    /// 前置解析的瞬态重试 — StatusCode=0(传输层失败)按次数退避重试，HTTP 真实状态码立即返回。
    /// <para>为何不放在 SendAsync：Poller 依赖 StatusCode==0 自行判瞬态，客户端层再重试会双重放大延迟。</para>
    /// <para>为何需要：前置解析在 Poller 之外，一次网络抖动曾让整个 run watch 整体 execution_failed（FIX011）。</para>
    /// </summary>
    private static async Task<GitHubApiResponse> SendResolveWithTransientRetryAsync(
        IGitHubApiClient client, HttpMethod method, string path,
        IReadOnlyDictionary<string, string>? query, CancellationToken ct) {
        var maxRetries = Math.Max(0, FeatureFlagCatalog.GetInt("GitHubToolHandlers.ResolveTransientRetries"));
        var baseDelayMs = Math.Max(0, FeatureFlagCatalog.GetInt("GitHubToolHandlers.ResolveRetryBaseDelayMs"));
        for (var attempt = 0; ; attempt++) {
            ct.ThrowIfCancellationRequested();
            var result = await client.SendAsync(method, path, query: query, ct: ct).ConfigureAwait(false);
            if (result.Success || result.StatusCode != 0 || attempt >= maxRetries) return result;
            await Task.Delay(TimeSpan.FromMilliseconds(baseDelayMs * (attempt + 1)), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 解析 run_id 并在失败时返回统一错误 — 消除 7 处重复的 resolve+fail 模式
    /// <para>成功返回 (resolvedId, null),失败返回 (null, errorResult)</para>
    /// </summary>
    private async Task<(string? RunId, ToolResult? Error)> ResolveRunIdOrFailAsync(
        IGitHubApiClient client, string owner, string repoName, string runId, CancellationToken ct) {
        var (resolved, error) = await ResolveRunIdAsync(client, owner, repoName, runId, ct).ConfigureAwait(false);
        if (error is not null)
            return (null, error);
        if (resolved is null)
            return (null, Fail($"Run '{runId}' 不存在。可能原因: ① run id 错误 ② run number 无对应 run ③ 仓库不存在或无权限。提示: 用 gh run list 查看 ID 列(11位数字),非 NUM 列;不传 --repo 时自动从 git remote 推断"));
        return (resolved, null);
    }

    /// <summary>
    /// 从 PR 号解析最新 run ID — 获取 PR head_sha 后查 runs 取最新一条（缺陷1: --pr 支持）
    /// </summary>
    private async Task<string?> ResolveRunIdFromPrAsync(IGitHubApiClient client, string owner, string repoName, int prNumber, CancellationToken ct) {
        // 反查索引: PR → run-id(命中则跳过 API 调用)
        var cachedRunId = await LogFilterRunner.TryGetRunIdByPrAsync(prNumber, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(cachedRunId)) return cachedRunId;

        var prResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/pulls/{prNumber}", ct: ct).ConfigureAwait(false);
        if (!prResult.Success) return null;
        string? headSha = null;
        try {
            using var doc = JsonDocument.Parse(prResult.Body);
            if (doc.RootElement.TryGetProperty("head", out var head) && head.TryGetProperty("sha", out var sha))
                headSha = sha.GetString();
        } catch (JsonException ex) { _logger?.LogWarning(ex, "解析 PR head_sha 失败"); }
        if (string.IsNullOrEmpty(headSha)) return null;
        var runId = await ResolveRunIdFromHeadShaAsync(client, owner, repoName, headSha, ct).ConfigureAwait(false);
        // 写入反查索引: PR → run-id
        if (!string.IsNullOrEmpty(runId))
            await LogFilterRunner.WriteRunIdByPrAsync(prNumber, runId, ct).ConfigureAwait(false);
        return runId;
    }

    /// <summary>
    /// 从 head_sha 查最新 Actions run ID — per_page=1 取最新一条（失败返回 null，调用方不区分原因）。
    /// </summary>
    private async Task<string?> ResolveRunIdFromHeadShaAsync(IGitHubApiClient client, string owner, string repoName, string headSha, CancellationToken ct) {
        var (runId, _) = await ResolveRunIdFromHeadShaOrFailAsync(client, owner, repoName, headSha, ct).ConfigureAwait(false);
        return runId;
    }

    /// <summary>
    /// 从 head_sha 查最新 Actions run ID（带失败原因）— API 失败返回结构化错误（瞬态/限流带错误码），
    /// 确实没有 run 时 RunId=null 且 Error=null（DSG064 D3：gh_pr_wait fail_fast 前置不再把网络失败误报成"未找到 run"）。
    /// </summary>
    private async Task<(string? RunId, ToolResult? Error)> ResolveRunIdFromHeadShaOrFailAsync(IGitHubApiClient client, string owner, string repoName, string headSha, CancellationToken ct) {
        // 反查索引: SHA → run-id(命中则跳过 API 调用)
        var cachedRunId = await LogFilterRunner.TryGetRunIdByShaAsync(headSha, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(cachedRunId)) return (cachedRunId, null);

        var runsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs",
            query: new Dictionary<string, string> { ["head_sha"] = headSha, ["per_page"] = "1" }, ct: ct).ConfigureAwait(false);
        if (!runsResult.Success) return (null, FailFromResponse(runsResult));
        string? resolvedRunId = null;
        try {
            using var doc = JsonDocument.Parse(runsResult.Body);
            if (doc.RootElement.TryGetProperty("workflow_runs", out var runs) && runs.GetArrayLength() > 0) {
                var first = runs[0];
                if (first.TryGetProperty("id", out var id))
                    resolvedRunId = id.GetRawText().Trim('"');
            }
        } catch (JsonException ex) { _logger?.LogWarning(ex, "解析 PR runs 失败"); }
        // 写入反查索引: SHA → run-id(提取到 try 外,扁平化避免嵌套超 2 层)
        if (!string.IsNullOrEmpty(resolvedRunId))
            await LogFilterRunner.WriteRunIdByShaAsync(headSha, resolvedRunId, ct).ConfigureAwait(false);
        return (resolvedRunId, null);
    }

    /// <summary>run_id 通常是 10-11 位数字,run number 是短数字(少于 10 位)</summary>
    private static bool IsLikelyRunNumber(string runId)
        => runId.Length > 0 && runId.Length < 10 && runId.All(char.IsDigit);

    /// <summary>从 run list JSON 中查找指定 run_number 对应的 run id</summary>
    private static string? FindRunIdByNumber(string json, string number, ILogger? logger) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.RunNumberLookupListResponse);
            if (resp is null) return null;
            foreach (var run in resp.WorkflowRuns) {
                if (run.RunNumber.ToString() == number)
                    return run.Id.ToString();
            }
        } catch (JsonException ex) {
            logger?.LogWarning(ex, "解析 run list JSON 失败,无法按 run_number 查找");
        }
        return null;
    }

    /// <summary>
    /// 从 API 获取 job 步骤列表 — 日志下载失败(cancelled job 等)时的回退方案。
    /// 调 GET /actions/jobs/{jobId} 获取 steps 数组，格式化为可读的步骤列表。
    /// </summary>
    private static async Task<string?> GetJobStepsFromApiAsync(IGitHubApiClient client, string owner, string repo, string? jobId, CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(jobId)) return null;
        var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/jobs/{jobId}", ct: ct).ConfigureAwait(false);
        if (!result.Success) return null;
        try {
            using var doc = JsonDocument.Parse(result.Body);
            if (!doc.RootElement.TryGetProperty("steps", out var steps)) return null;
            var sb = new StringBuilder(512);
            foreach (var step in steps.EnumerateArray()) {
                var name = step.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var status = step.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
                var conclusion = step.TryGetProperty("conclusion", out var c) ? c.GetString() ?? "" : "";
                var number = step.TryGetProperty("number", out var num) ? num.GetInt32() : 0;
                var marker = GetStepMarker(conclusion, status);
                var state = !string.IsNullOrEmpty(conclusion) ? conclusion : status;
                sb.AppendLine($"  {marker} #{number,2} {name} [{state}]");
            }
            return sb.ToString().TrimEnd();
        } catch (JsonException) {
            return null;
        }
    }

    /// <summary>步骤状态标记 — 委托 CiJobSeverity.FromConclusion 统一映射,保留 status 特异显示(⏳ in_progress / ⏸ pending)</summary>
    private static string GetStepMarker(string conclusion, string status)
        => CiJobSeverityExtensions.FromConclusion(conclusion, status) switch {
            CiJobSeverity.Success   => "✅",
            CiJobSeverity.Failure   => "❌",
            CiJobSeverity.Cancelled => "⊘",
            CiJobSeverity.TimedOut  => "⏱",
            CiJobSeverity.Skipped   => "⊟",
            _ when status == "in_progress" => "⏳",
            _ when status == "pending" => "⏸",
            _ => "  ",
        };

    /// <summary>
    /// 日志下载失败(cancelled job 等)时从 API 回退获取步骤列表 — 返回 null 表示无需回退。
    /// </summary>
    private async Task<ToolResult?> TryGetStepsFromApiFallbackAsync(GhRepoCtx repo, string runId, string? jobId, RunLogSummary summary) {
        var isLogError = summary.StepLineCounts.Count == 1 && summary.StepLineCounts.ContainsKey("ERROR");
        if (!isLogError) return null;
        var apiSteps = await GetJobStepsFromApiAsync(repo.Client, repo.Owner, repo.Repo, jobId, repo.Ct).ConfigureAwait(false);
        return apiSteps is not null ? Ok(apiSteps, $"Run {runId} 步骤列表(API 回退,日志不可用):") : null;
    }


}
