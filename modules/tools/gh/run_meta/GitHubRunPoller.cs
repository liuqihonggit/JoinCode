namespace McpToolDispatch;

/// <summary>
/// GitHub Actions 轮询器 — 状态机驱动指数退避轮询,完成才返回唤醒 LLM
/// <para>替代 LLM 的 sleep+轮询模式:工具内部阻塞等待,一次 LLM 往返拿到最终结果</para>
/// <para>状态机: Polling → Completed/Timeout/Error(终态),Transition 为纯函数</para>
/// <para>指数退避: 初始间隔 ×1.5 每次,上限 60s</para>
/// <para>单次请求超时作为瞬态错误重试；总期限通过链接令牌取消在途请求</para>
/// <para>公共引擎 PollUntilAsync 消除两个 wait 方法的重复,各方法只传 poll + progressMessage</para>
/// </summary>
internal static class GitHubRunPoller {
    private static readonly TimeSpan MaxPollInterval = FeatureFlagCatalog.GetTimeSpan("GitHubRunPoller.MaxPollIntervalMs");

    // === 公共轮询引擎(状态机驱动) ===

    /// <summary>
    /// 状态机轮询引擎 — 单一循环编排,状态转换/退避/进度报告均为纯函数
    /// <para>循环体: poll → transition → (终态返回 / 进度报告 → 退避延迟)</para>
    /// </summary>
    /// <typeparam name="T">轮询值类型(RunPollData/PrPollData)</typeparam>
    /// <param name="pollOnce">单次轮询 IO 操作,返回 (Kind, Value, Error)</param>
    /// <param name="progressMessage">从轮询值提取进度核心消息(不含轮询次数,引擎附加)</param>
    /// <param name="timeout">总超时</param>
    /// <param name="initialInterval">初始轮询间隔</param>
    /// <param name="onProgress">进度回调(可为空)</param>
    /// <param name="progressType">进度类型标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>(State, Value, Error, PollCount, ElapsedMs)</returns>
    private static async Task<(PollState State, T? Value, string? Error, int PollCount, long ElapsedMs)> PollUntilAsync<T>(
        Func<CancellationToken, Task<(PollOutcomeKind Kind, T Value, string? Error)>> pollOnce,
        Func<T?, string> progressMessage,
        TimeSpan timeout, TimeSpan initialInterval,
        ToolProgressCallback? onProgress, string progressType,
        CancellationToken ct) {
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var interval = initialInterval;
        var pollCount = 0;
        var startTime = Environment.TickCount64;
        T? value = default;
        string? error = null;

        while (true) {
            ct.ThrowIfCancellationRequested();
            if (timeoutCts.IsCancellationRequested)
                return (PollState.Timeout, value, error, pollCount, Environment.TickCount64 - startTime);

            pollCount++;
            PollOutcomeKind kind;
            try {
                var outcome = await pollOnce(waitCts.Token).ConfigureAwait(false);
                kind = outcome.Kind;
                error = outcome.Error;
                if (outcome.Value is not null)
                    value = outcome.Value;
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                kind = PollOutcomeKind.Continue;
                error = "单次请求超时，等待重试";
            } catch (Exception ex) when (!ct.IsCancellationRequested && (ex is IOException || ex is HttpRequestException)) {
                kind = PollOutcomeKind.TransientError;
                error = $"读取 GitHub API 响应失败: {ex.Message}";
            }

            var elapsedMs = Environment.TickCount64 - startTime;
            var state = Transition(kind, timeoutCts.IsCancellationRequested);

            if (state is not PollState.Polling)
                return (state, value, error, pollCount, elapsedMs);

            var message = progressMessage(value);
            if (error is not null)
                message += $"；{error.ReplaceLineEndings(" ")}";
            ReportProgress(onProgress, progressType, message, pollCount, elapsedMs);

            ct.ThrowIfCancellationRequested();
            if (timeoutCts.IsCancellationRequested)
                return (PollState.Timeout, value, error, pollCount, Environment.TickCount64 - startTime);
            if (!await TryDelayAsync(interval, waitCts.Token, ct).ConfigureAwait(false))
                return (PollState.Timeout, value, error, pollCount, Environment.TickCount64 - startTime);
            interval = ExponentialBackoff(interval);
        }
    }

    /// <summary>状态转换 — 纯函数,无 IO</summary>
    private static PollState Transition(PollOutcomeKind kind, bool timedOut) => kind switch {
        PollOutcomeKind.Error => PollState.Error,
        PollOutcomeKind.Completed => PollState.Completed,
        PollOutcomeKind.FailFast => PollState.FastFailed,
        _ => timedOut ? PollState.Timeout : PollState.Polling
    };

    /// <summary>
    /// 瞬态失败（传输层失败 / 请求超时类状态码 / 5xx / 限流）继续轮询；确定性失败（401/404/422 等）终态。
    /// <para>与 <see cref="GitHubApiFailures"/> 同一判据（DSG066 D1），不再各自维护状态码集合。</para>
    /// </summary>
    private static PollOutcomeKind ClassifyApiFailure(GitHubApiResponse response)
        => GitHubApiFailures.IsTransientResponse(response) ? PollOutcomeKind.TransientError : PollOutcomeKind.Error;

    /// <summary>指数退避 — 纯函数</summary>
    private static TimeSpan ExponentialBackoff(TimeSpan interval)
        => TimeSpan.FromTicks(Math.Min(interval.Ticks * 3 / 2, MaxPollInterval.Ticks));

    /// <summary>等待退避间隔；总期限取消返回 false，调用方取消继续抛出。</summary>
    private static async Task<bool> TryDelayAsync(TimeSpan interval, CancellationToken waitCt, CancellationToken callerCt) {
        try {
            await Task.Delay(interval, waitCt).ConfigureAwait(false);
            return true;
        } catch (OperationCanceledException) when (!callerCt.IsCancellationRequested) {
            return false;
        }
    }

    private static void ReportProgress(
        ToolProgressCallback? onProgress, string progressType,
        string coreMessage, int pollCount, long elapsedMs) {
        if (onProgress is null) return;
        onProgress(new ToolProgressData {
            ProgressType = progressType,
            ToolUseId = ToolUseId.From($"{progressType}-{pollCount}"),
            Message = $"{coreMessage} (第 {pollCount} 次轮询, 已等待 {elapsedMs / 1000}s)",
            ElapsedTimeMs = elapsedMs,
        });
    }

    // === Run 等待 ===

    /// <summary>
    /// 轮询 Actions Run 直到 status==completed、超时或取消
    /// </summary>
    internal static async Task<RunWaitResult> WaitForRunCompletionAsync(
        IGitHubApiClient apiClient, string owner, string repo, string runId,
        TimeSpan timeout, TimeSpan initialInterval,
        ToolProgressCallback? onProgress, string progressType,
        CancellationToken ct) {
        var (state, value, error, pollCount, elapsedMs) = await PollUntilAsync(
            ct => PollRunOnceAsync(apiClient, owner, repo, runId, ct),
            v => $"Run {runId}: {v?.Status ?? "unknown"}",
            timeout, initialInterval, onProgress, progressType, ct).ConfigureAwait(false);

        if (state == PollState.Error) return RunWaitResult.FromError(error ?? "轮询失败", pollCount);
        if (state == PollState.Timeout)
            return RunWaitResult.FromTimeout(value?.Status ?? "unknown", value?.Body ?? string.Empty, error, pollCount, elapsedMs);
        if (value is null) throw new InvalidOperationException("[gh] 轮询完成但无数据");
        return state switch {
            PollState.Completed => RunWaitResult.Completed(value.Conclusion ?? "unknown", value.Body, pollCount, elapsedMs),
            _ => RunWaitResult.FromError(error ?? "轮询失败", pollCount)
        };
    }

    /// <summary>
    /// 单次 Run 轮询 — IO 操作,返回 (Kind, Value, Error)
    /// </summary>

    private static async Task<(PollOutcomeKind, RunPollData?, string?)> PollRunOnceAsync(
        IGitHubApiClient apiClient, string owner, string repo, string runId, CancellationToken ct) {
        var result = await apiClient.SendAsync(
            HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs/{runId}", ct: ct).ConfigureAwait(false);
        if (!result.Success)
            return (ClassifyApiFailure(result), default, result.Error);

        var (status, conclusion, statusError) = ParseRunStatus(result.Body);
        if (statusError is not null) return (PollOutcomeKind.Error, default, statusError);
        var data = new RunPollData { Status = status ?? "unknown", Conclusion = conclusion, Body = result.Body };
        var kind = status == "completed" ? PollOutcomeKind.Completed : PollOutcomeKind.Continue;
        return (kind, data, null);
    }

    // === PR checks 等待 ===

    /// <summary>
    /// 轮询 PR 所有 check-runs 直到全部 status==completed、超时或取消
    /// </summary>
    internal static async Task<PrWaitResult> WaitForPrChecksCompletionAsync(
        IGitHubApiClient apiClient, string owner, string repo, string headSha, string prNumber,
        TimeSpan timeout, TimeSpan initialInterval,
        ToolProgressCallback? onProgress, string progressType,
        CancellationToken ct) {
        var (state, value, error, pollCount, elapsedMs) = await PollUntilAsync(
            ct => PollPrChecksOnceAsync(apiClient, owner, repo, headSha, ct),
            v => $"PR #{prNumber}: {v?.Summary ?? "状态未知"}",
            timeout, initialInterval, onProgress, progressType, ct).ConfigureAwait(false);

        if (state == PollState.Error) return PrWaitResult.FromError(error ?? "轮询失败", pollCount);
        if (state == PollState.Timeout)
            return PrWaitResult.FromTimeout(value?.Summary ?? "状态未知", value?.Body ?? string.Empty, pollCount, elapsedMs);
        if (value is null) throw new InvalidOperationException("[gh] 轮询完成但无数据");
        return state switch {
            PollState.Completed => PrWaitResult.Completed(value.Summary, value.FailCount, value.Body, pollCount, elapsedMs),
            _ => PrWaitResult.FromError(error ?? "轮询失败", pollCount)
        };
    }

    /// <summary>
    /// 单次 PR checks 轮询 — IO 操作,返回 (Kind, Value, Error)
    /// </summary>

    private static async Task<(PollOutcomeKind, PrPollData?, string?)> PollPrChecksOnceAsync(
        IGitHubApiClient apiClient, string owner, string repo, string headSha, CancellationToken ct) {
        var result = await apiClient.SendAsync(
            HttpMethod.Get, $"repos/{owner}/{repo}/commits/{headSha}/check-runs",
            query: new Dictionary<string, string> { ["per_page"] = "100" }, ct: ct).ConfigureAwait(false);
        if (!result.Success)
            return (ClassifyApiFailure(result), default, result.Error);

        var (allCompleted, summary, failCount) = ParseCheckRunsStatus(result.Body);
        var data = new PrPollData { Summary = summary, FailCount = failCount, Body = result.Body };
        var kind = allCompleted ? PollOutcomeKind.Completed : PollOutcomeKind.Continue;
        return (kind, data, null);
    }

    // === Run jobs fail-fast 监控 ===

    /// <summary>
    /// 轮询 Run 的 jobs,发现任何 job failure 立即返回(fail-fast),或 run completed 返回
    /// <para>并行查 run status + jobs,发现 conclusion=failure/cancelled/timed_out 的 job 立即终止</para>
    /// <para>替代等整个 run completed 才发现错误:CI 运行中某 job 失败即可拉日志唤醒 LLM</para>
    /// </summary>
    internal static async Task<JobWatchResult> WatchRunJobsForFailureAsync(
        IGitHubApiClient apiClient, string owner, string repo, string runId,
        TimeSpan timeout, TimeSpan initialInterval,
        ToolProgressCallback? onProgress, string progressType,
        CancellationToken ct) {
        var (state, value, error, pollCount, elapsedMs) = await PollUntilAsync(
            ct => PollRunJobsOnceAsync(apiClient, owner, repo, runId, ct),
            v => $"Run {runId}: {v?.Summary ?? "状态未知"}",
            timeout, initialInterval, onProgress, progressType, ct).ConfigureAwait(false);

        if (state == PollState.Error) return JobWatchResult.FromError(error ?? "轮询失败", pollCount);
        if (state == PollState.Timeout)
            return JobWatchResult.FromTimeout(value?.Summary ?? "状态未知", pollCount, elapsedMs);
        if (value is null) throw new InvalidOperationException("[gh] 轮询完成但无数据");
        return state switch {
            PollState.Completed => JobWatchResult.Completed(value.RunConclusion, value.FailedJobIds, value.Summary, pollCount, elapsedMs),
            PollState.FastFailed => JobWatchResult.FailFast(value.RunConclusion, value.FailedJobIds, value.Summary, pollCount, elapsedMs),
            _ => JobWatchResult.FromError(error ?? "轮询失败", pollCount)
        };
    }

    /// <summary>
    /// 单次 Run jobs 轮询 — 并行查 run status + jobs,发现 failure job 返回 FailFast
    /// </summary>

    private static async Task<(PollOutcomeKind, JobWatchData?, string?)> PollRunJobsOnceAsync(
        IGitHubApiClient apiClient, string owner, string repo, string runId, CancellationToken ct) {
        var runTask = apiClient.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs/{runId}", ct: ct);
        var jobsTask = apiClient.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs/{runId}/jobs",
            query: new Dictionary<string, string> { ["per_page"] = "100" }, paginate: true, ct: ct);
        await Task.WhenAll(runTask, jobsTask).ConfigureAwait(false);
        var runResult = await runTask.ConfigureAwait(false);
        var jobsResult = await jobsTask.ConfigureAwait(false);

        if (!runResult.Success) return (ClassifyApiFailure(runResult), default, runResult.Error);
        if (!jobsResult.Success) return (ClassifyApiFailure(jobsResult), default, jobsResult.Error);

        var (runStatus, runConclusion, statusError) = ParseRunStatus(runResult.Body);
        if (statusError is not null) return (PollOutcomeKind.Error, default, statusError);
        var (failedJobIds, jobSummary) = ParseJobsForFailure(jobsResult.Body);

        var status = runStatus ?? "unknown";
        var summary = $"{jobSummary} | run: {status}";
        var data = new JobWatchData { RunStatus = status, RunConclusion = runConclusion, FailedJobIds = failedJobIds, Summary = summary };

        if (failedJobIds.Count > 0) return (PollOutcomeKind.FailFast, data, null);
        if (status == "completed") {
            if (CiJobSeverityExtensions.FromConclusion(runConclusion).IsAnomaly())
                return (PollOutcomeKind.FailFast, data, null);
            return (PollOutcomeKind.Completed, data, null);
        }
        return (PollOutcomeKind.Continue, data, null);
    }

    /// <summary>
    /// 从 jobs JSON 解析失败 job ID 列表 + 进度汇总(纯函数)
    /// </summary>
    private static (List<long> failedJobIds, string summary) ParseJobsForFailure(string json) {
        var failedJobIds = new List<long>();
        var completed = 0; var inProgress = 0; var queued = 0; var failed = 0;
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.RunJobListResponse);
            if (resp?.Jobs is null) return ([], "解析 jobs 失败");
            foreach (var job in resp.Jobs) {
                var status = job.Status ?? "";
                var conclusion = job.Conclusion ?? "";
                if (status != "completed") {
                    if (status == "queued") queued++; else inProgress++;
                    continue;
                }
                if (CiJobSeverityExtensions.FromConclusion(conclusion).IsAnomaly()) {
                    failed++;
                    if (job.Id.Value != 0) failedJobIds.Add(job.Id.Value);
                } else {
                    completed++;
                }
            }
        } catch {
            return ([], "解析 jobs 失败");
        }
        return (failedJobIds, $"{completed} 完成, {failed} 失败, {inProgress} 进行中, {queued} 排队");
    }

    // === JSON 解析(纯函数) ===

    /// <summary>
    /// 从 run JSON 解析 status 和 conclusion
    /// </summary>
    private static (string? status, string? conclusion, string? error) ParseRunStatus(string json) {
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.RunDetailResponse);
            return (resp?.Status, resp?.Conclusion, null);
        } catch (Exception ex) {
            return (null, null, $"解析 run 状态失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 从 check-runs JSON 解析是否全部完成,并构建汇总文本和失败数
    /// </summary>
    private static (bool allCompleted, string summary, int failCount) ParseCheckRunsStatus(string json) {
        var passCount = 0; var failCount = 0; var pendingCount = 0; var skipCount = 0;
        var allCompleted = true;
        try {
            var resp = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.CheckRunListResponse);
            if (resp?.CheckRuns is null) return (false, "解析 check-runs 失败", 0);
            foreach (var run in resp.CheckRuns) {
                var status = run.Status ?? "";
                var conclusion = run.Conclusion;

                if (status != "completed") {
                    allCompleted = false;
                    pendingCount++;
                    continue;
                }
                var display = CiJobSeverityExtensions.FromConclusion(conclusion, status).ToDisplayShort();
                switch (display) {
                    case "pass": passCount++; break;
                    case "fail": failCount++; break;
                    case "skipping": skipCount++; break;
                    default: pendingCount++; break;
                }
            }
        } catch {
            return (false, "解析 check-runs 失败", 0);
        }
        var summary = $"{passCount} 通过, {failCount} 失败, {pendingCount} 进行中, {skipCount} 跳过";
        return (allCompleted, summary, failCount);
    }
}
