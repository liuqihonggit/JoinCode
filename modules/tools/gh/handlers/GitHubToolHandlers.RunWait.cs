namespace McpToolDispatch;

/// <summary>GitHub Actions Run 工具 — run rerun/cancel/wait。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 重跑 Actions Run — 默认只重跑失败的 job，支持 debug 日志和指定 job 重跑，调 REST API POST rerun-failed-jobs/rerun-jobs/rerun
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRunRerun, "重跑 Actions Run(默认只重跑失败的 job,支持 debug 日志和指定 job)", "github")]
    public async Task<ToolResult> GhRunRerunAsync(
        [McpToolParameter(WellKnownParam.RunId)] string run_id,
        [McpToolParameter("是否只重跑失败的 job(默认 true)", Required = false)] bool? failed_only = null,
        [McpToolParameter("启用 debug 日志(可选)", Required = false)] bool? debug = null,
        [McpToolParameter("指定重跑的 job ID(可选,逗号分隔多个,设置后只重跑这些 job)", Required = false)] string? job = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, run_id, cancellationToken).ConfigureAwait(false);
            if (runIdError is not null) return runIdError;
            var path = "";
            var body = "{}";
            if (!string.IsNullOrWhiteSpace(job)) {
                path = $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}/rerun-jobs";
                var jobIds = GitHubRunLogFilter.ParseJobIds(job);
                jobIds.RemoveAll(id => id <= 0);
                body = JsonSerializer.Serialize(new RunRerunJobsRequest { JobIds = jobIds, EnableDebugLogging = debug == true ? true : null }, GitHubApiJsonContext.Safe.RunRerunJobsRequest);
            } else if (failed_only != false) {
                path = $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}/rerun-failed-jobs";
                body = debug == true ? """{"enable_debug_logging":true}""" : "{}";
            } else {
                path = $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}/rerun";
                body = debug == true ? """{"enable_debug_logging":true}""" : "{}";
            }
            var result = await client.SendAsync(HttpMethod.Post, path, body, ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已重跑 Run {resolvedRunId}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 取消 Actions Run — 调 REST API POST cancel
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRunCancel, "取消 Actions Run", "github")]
    public async Task<ToolResult> GhRunCancelAsync(
        [McpToolParameter(WellKnownParam.RunId)] string run_id,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, run_id, cancellationToken).ConfigureAwait(false);
            if (runIdError is not null) return runIdError;
            var result = await client.SendAsync(HttpMethod.Post, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}/cancel", ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已取消 Run {resolvedRunId}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 等待 Actions Run 完成 — 指数退避轮询直到 status==completed,通过 onProgress 报告进度,完成才返回唤醒 LLM
    /// <para>替代 LLM 的 sleep+gh_run_view 轮询模式:工具内部阻塞,一次往返拿到最终结果</para>
    /// <para>信号模型:轮询发现 completed 触发返回(唤醒 LLM),非 sleep 固定等待</para>
    /// <para>指数退避:初始 5s ×1.5 每次,上限 60s,默认超时 30 分钟</para>
    /// <para>fail_fast=true:轮询 jobs 级别,发现任何 job failure 立即拉日志返回(不等整个 run completed)</para>
    /// </summary>

    [McpTool(GitHubToolNameEnumConstants.GhRunWait, "等待 Actions Run 完成(指数退避轮询+进度回调,完成才返回;fail_fast=运行中 job 失败立即返回)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhRunWaitAsync(
        [McpToolParameter(WellKnownParam.RunId)] string run_id,
        [McpToolParameter("超时秒数(默认 1800=30分钟)", Required = false)] int? timeout_seconds = null,
        [McpToolParameter("初始轮询间隔秒数(默认 5,指数退避×1.5上限60s)", Required = false)] int? poll_interval_seconds = null,
        [McpToolParameter("fail_fast=true 轮询 jobs 级别,发现 job failure 立即拉日志返回(不等 run completed)", Required = false)] bool? fail_fast = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default,
        ToolProgressCallback? onProgress = null)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var timeout = TimeSpan.FromSeconds(Math.Clamp(timeout_seconds ?? FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitDefaultTimeoutSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.MinPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitMaxTimeoutSeconds")));
            var initialInterval = TimeSpan.FromSeconds(Math.Clamp(poll_interval_seconds ?? FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitDefaultPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.MinPollIntervalSeconds"), FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitMaxPollIntervalSeconds")));
            var startTime = Environment.TickCount64;
            using var timeoutCts = new CancellationTokenSource(timeout);
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            try {
                var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, run_id, waitCts.Token).ConfigureAwait(false);
                if (runIdError is not null) {
                    if (waitCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                        return RunWaitPreflightTimeout(run_id, timeout);
                    return runIdError;
                }
                var remaining = timeout - TimeSpan.FromMilliseconds(Environment.TickCount64 - startTime);
                if (remaining <= TimeSpan.Zero)
                    return RunWaitPreflightTimeout(run_id, timeout);
                if (resolvedRunId is null) throw new InvalidOperationException("[gh] run id 解析失败但无错误消息");
                return await GhRunWaitCoreAsync(client, owner, repoName, resolvedRunId, remaining, timeout, initialInterval, fail_fast == true, common?.WorkingDir, cancellationToken, onProgress).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                return RunWaitPreflightTimeout(run_id, timeout);
            }
        }).ConfigureAwait(false);

    /// <summary>run_id 前置解析阶段的总超时结果，与轮询超时保持同一诱导语义。</summary>
    private static ToolResult RunWaitPreflightTimeout(string runId, TimeSpan timeout) {
        var message = $"Run {runId} 等待超时({timeout.TotalSeconds:F0}s),当前状态: unknown。用 gh_run_view {runId} 手动查看,或增大 timeout_seconds";
        return Ok($"轮询次数: 0\n{message}", $"⚠ Run {runId} 超时");
    }

    /// <summary>
    /// GhRunWait 核心逻辑 — 指数退避轮询直到 completed,失败时下载日志到磁盘
    /// <para>fail_fast=true:委托 GhRunWaitFailFastAsync 做 job 级别监控</para>
    /// </summary>
    private Task<ToolResult> GhRunWaitCoreAsync(IGitHubApiClient client, string owner, string repoName, string runId, TimeSpan timeout, TimeSpan totalTimeout, TimeSpan initialInterval, bool failFast, string? workingDir, CancellationToken ct, ToolProgressCallback? onProgress) {
        return WithCacheDisabledAsync(() => GhRunWaitCoreInnerAsync(client, owner, repoName, runId, timeout, totalTimeout, initialInterval, failFast, workingDir, ct, onProgress));
    }

    private async Task<ToolResult> GhRunWaitCoreInnerAsync(IGitHubApiClient client, string owner, string repoName, string runId, TimeSpan timeout, TimeSpan totalTimeout, TimeSpan initialInterval, bool failFast, string? workingDir, CancellationToken ct, ToolProgressCallback? onProgress) {
        if (failFast)
            return await GhRunWaitFailFastAsync(client, owner, repoName, runId, timeout, totalTimeout, initialInterval, workingDir, ct, onProgress).ConfigureAwait(false);
        var waitResult = await GitHubRunPoller.WaitForRunCompletionAsync(
            client, owner, repoName, runId, timeout, initialInterval,
            onProgress, "gh_run_wait", ct).ConfigureAwait(false);
        if (waitResult.Outcome == RunWaitOutcome.Error)
            return Fail(waitResult.Error ?? "轮询失败");
        if (waitResult.Outcome == RunWaitOutcome.Timeout)
            return Ok(
                BuildRunWaitSummary(waitResult.Body ?? string.Empty, runId, waitResult.PollCount, waitResult.ElapsedMs)
                    + (string.IsNullOrWhiteSpace(waitResult.Error) ? string.Empty : $"\n最后错误: {waitResult.Error}"),
                $"⚠ Run {runId} 等待超时({totalTimeout.TotalSeconds:F0}s),当前状态: {waitResult.Conclusion}。用 gh_run_view {runId} 手动查看,或增大 timeout_seconds");
        var conclusion = waitResult.Conclusion ?? "unknown";
        var summary = BuildRunWaitSummary(waitResult.Body ?? string.Empty, runId, waitResult.PollCount, waitResult.ElapsedMs);
        if (!IsFailedConclusion(conclusion))
            return Ok(summary, $"Run {runId} 已完成: {conclusion}");
        var logContent = await FetchFailedJobLogsInlineAsync(owner, repoName, runId, null, ct).ConfigureAwait(false);
        var logBundle = await BuildCiFailureLogsSectionAsync(owner, repoName, runId, workingDir, null, ct).ConfigureAwait(false);
        return Ok(summary + $"\n\n❌ Run {runId} 失败{logBundle}\n\n📄 失败日志(从 LSM 缓存读):\n{logContent}", $"Run {runId} 已完成: ❌ {conclusion}");
    }

    /// <summary>
    /// GhRunWait fail-fast 模式 — 轮询 jobs 级别,发现任何 job failure 立即拉日志到磁盘返回唤醒 LLM
    /// <para>不等整个 run completed,CI 运行中某 job 失败即触发返回</para>
    /// <para>并行查 run status + jobs,发现 conclusion=failure/cancelled/timed_out 的 job 立即终止轮询</para>
    /// </summary>
    private async Task<ToolResult> GhRunWaitFailFastAsync(IGitHubApiClient client, string owner, string repoName, string runId, TimeSpan timeout, TimeSpan totalTimeout, TimeSpan initialInterval, string? workingDir, CancellationToken ct, ToolProgressCallback? onProgress) {
        var watchResult = await GitHubRunPoller.WatchRunJobsForFailureAsync(
            client, owner, repoName, runId, timeout, initialInterval,
            onProgress, "gh_run_wait_failfast", ct).ConfigureAwait(false);

        if (watchResult.Outcome == RunWaitOutcome.Error)
            return Fail(watchResult.Error ?? "轮询失败");
        if (watchResult.Outcome == RunWaitOutcome.Timeout)
            return Ok(
                $"⚠ Run {runId} 等待超时({totalTimeout.TotalSeconds:F0}s)。{watchResult.Summary}\n轮询次数: {watchResult.PollCount}, 耗时: {watchResult.ElapsedMs / 1000}s\n用 gh_run_view {runId} 手动查看,或增大 timeout_seconds",
                $"⚠ Run {runId} 超时");

        var failedJobIds = watchResult.FailedJobIds;
        var isFailFast = watchResult.Outcome == RunWaitOutcome.FailFast;
        var summary = $"{watchResult.Summary}\n轮询次数: {watchResult.PollCount}, 耗时: {watchResult.ElapsedMs / 1000}s";

        if (failedJobIds.Count == 0) {
            var conclusion = watchResult.RunConclusion ?? "unknown";
            var cancelPrefix = CiJobSeverityExtensions.FromConclusion(conclusion) switch {
                CiJobSeverity.Cancelled => $"❌ Run {runId} 已取消(conclusion: {conclusion})",
                CiJobSeverity.TimedOut  => $"❌ Run {runId} 已超时(conclusion: {conclusion})",
                CiJobSeverity.Failure   => $"❌ Run {runId} 失败(conclusion: {conclusion})",
                _                       => $"Run {runId} 已完成: {conclusion}"
            };
            return Ok(summary, cancelPrefix);
        }

        if (isFailFast)
            StartBackgroundCiMonitor(client, owner, repoName, runId, [.. failedJobIds]);

        var prefix = isFailFast ? $"⚠ fail-fast: Run {runId} 运行中发现失败 job,立即返回(后台继续监控其他 job,用 gh ci alerts 调阅)" : $"Run {runId} 已完成: ❌ {watchResult.RunConclusion ?? "failure"}";
        var jobList = string.Join(",", failedJobIds);
        var logContent = await FetchFailedJobLogsInlineAsync(owner, repoName, runId, failedJobIds, ct).ConfigureAwait(false);
        var logBundle = await BuildCiFailureLogsSectionAsync(owner, repoName, runId, workingDir, failedJobIds, ct).ConfigureAwait(false);
        return Ok(summary + $"\n\n❌ 失败 job: {jobList}{logBundle}\n\n📄 失败日志(从 LSM 缓存读,--refresh 可强制刷新):\n{logContent}", prefix);
    }

    /// <summary>
    /// DSG064 P8 — CI 失败日志并行落盘段落：开关关闭 / 无日志运行器 / 无失败 job 返回空串。
    /// <para>单个 job 失败或落盘异常只记日志不抛错 —— 等待结果本身仍然成功。</para>
    /// </summary>
    private async Task<string> BuildCiFailureLogsSectionAsync(
        string owner, string repo, string runId, string? workingDir, IReadOnlyList<long>? failedJobIds, CancellationToken ct) {
        if (_logFilterRunner is null || !JccFeatureFlags.GhCiFailureLogsEnabled) return string.Empty;
        try {
            var bundle = await CiFailureLogExporter.TryExportAsync(
                _logFilterRunner, _fs,
                new CiFailureLogExportRequest(owner, repo, runId, workingDir, failedJobIds), ct).ConfigureAwait(false);
            return bundle is null ? string.Empty : "\n\n" + bundle.FormatSection();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "CI 失败日志落盘异常（忽略，不影响等待结果）");
            return string.Empty;
        }
    }

    /// <summary>
    /// 从 LSM 缓存拉失败 job 日志,内联返回给 AI — 优先命中缓存(gh:log:前缀),未命中则从 API 下载并写缓存
    /// <para>jobIds 非 null 时拉指定 job;为 null 时自动查所有失败 job(GetFailedJobLogsAsync)</para>
    /// <para>限制 maxLines=200 行避免塞爆 LLM 上下文</para>
    /// </summary>
    private async Task<string> FetchFailedJobLogsInlineAsync(string owner, string repo, string runId, List<long>? jobIds, CancellationToken ct) {
        if (_logFilterRunner is null) return "(日志过滤运行器未初始化)";
        var maxLines = FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitLogMaxLines"); // yaml默认 200
        var sb = new StringBuilder();
        var lineCount = 0;
        try {
            var logStream = jobIds is not null && jobIds.Count > 0
                ? _logFilterRunner.DownloadJobsParallelAsync(owner, repo, runId, jobIds, false, ct)
                : _logFilterRunner.GetFailedJobLogsAsync(owner, repo, runId, false, ct);
            await foreach (var line in logStream.ConfigureAwait(false)) {
                if (lineCount >= maxLines) {
                    sb.AppendLine($"... (截断,超过 {maxLines} 行,用 gh run view {runId} --log 查看完整日志)");
                    break;
                }
                sb.AppendLine(line);
                lineCount++;
            }
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "拉取失败 job 日志异常,返回已获取的部分");
            if (lineCount == 0) sb.AppendLine($"[ERROR] 日志拉取失败: {ex.Message}");
        }
        return lineCount == 0 ? "(无日志输出)" : sb.ToString();
    }

    /// <summary>
    /// 判断 conclusion 是否为失败(failure/cancelled/timed_out) — 委托 CiJobSeverity.IsAnomaly 统一实现
    /// </summary>
    private static bool IsFailedConclusion(string conclusion)
        => CiJobSeverityExtensions.FromConclusion(conclusion).IsAnomaly();

    /// <summary>
    /// 启动后台 CI 监控任务 — fire-and-forget,持续轮询 run 的其他 job,新失败 job 写告警到 LSM
    /// <para>从 GhRunWaitFailFastAsync 返回前启动,利用 jcc 长驻进程持续运行</para>
    /// <para>告警写入 LSM(key=gh:ci_alert:前缀),AI 用 gh ci alerts 调阅;日志用 gh run view --log 从 LSM 缓存读</para>
    /// <para>异常在任务内部吞掉+日志,不影响主流程;run completed 后自动退出</para>
    /// </summary>
    private void StartBackgroundCiMonitor(
        IGitHubApiClient client, string owner, string repo, string runId,
        HashSet<long> reportedJobIds) {
        _ = FireAndForgetTask<Unit>.Run(async ct => {
            try {
                using var timer = new PeriodicTimer(FeatureFlagCatalog.GetTimeSpan("GitHubToolHandlers.IntervalMs"));
                while (await timer.WaitForNextTickAsync(CancellationToken.None).ConfigureAwait(false)) {
                    var runResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs/{runId}").ConfigureAwait(false);
                    if (!runResult.Success) continue;
                    string? status = null;
                    try {
                        var run = JsonSerializer.Deserialize(runResult.Body, GitHubApiJsonContext.Safe.RunDetailResponse);
                        status = run?.Status;
                    } catch (JsonException ex) { _logger?.LogWarning(ex, "后台监控解析 run status 失败: runId={RunId}", runId); }
                    if (status == "completed") return;

                    var jobsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs/{runId}/jobs",
                        query: new Dictionary<string, string> { ["per_page"] = "100" }, paginate: true).ConfigureAwait(false);
                    if (!jobsResult.Success) continue;

                    List<(long Id, string Name, string Conclusion)> newFailedJobs;
                    try {
                        var resp = JsonSerializer.Deserialize(jobsResult.Body, GitHubApiJsonContext.Safe.RunJobListResponse);
                        newFailedJobs = [];
                        if (resp?.Jobs is not null) {
                            foreach (var job in resp.Jobs) {
                                if (job.Id.Value == 0) continue;
                                if (!CiJobSeverityExtensions.FromConclusion(job.Conclusion).IsAnomaly()) continue;
                                if (reportedJobIds.Contains(job.Id.Value)) continue;
                                reportedJobIds.Add(job.Id.Value);
                                newFailedJobs.Add((job.Id.Value, job.Name, job.Conclusion ?? "failure"));
                            }
                        }
                    } catch (JsonException ex) { _logger?.LogWarning(ex, "后台监控解析 jobs 失败: runId={RunId}", runId); continue; }

                    foreach (var (jobId, jobName, conclusion) in newFailedJobs)
                        await WriteCiAlertToKvStoreAsync(runId, jobId, jobName, conclusion, CancellationToken.None).ConfigureAwait(false);
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "后台 CI 监控任务异常退出: runId={RunId}", runId);
            }
        }, $"gh-ci-monitor-{runId}");
    }

    /// <summary>
    /// 写 CI 告警通知到 LSM-Tree — key=gh:ci_alert:{run_id}:{job_id}:{timestamp},value=JSON(CiAlertDto)
    /// <para>复用 IKvStore(LSM-Tree PithosKvStore),禁止用文件系统(见 persistence-reuse-lsm-tree)</para>
    /// <para>AI 用 gh ci alerts 调阅,ScanAsync 范围扫描 gh:ci_alert: 前缀;日志用 gh run view --log 从 LSM 缓存读</para>
    /// </summary>
    private async Task WriteCiAlertToKvStoreAsync(string runId, long jobId, string jobName, string conclusion, CancellationToken ct) {
        if (_cacheService is null) return;
        var alert = new CiAlertDto {
            RunId = runId, JobId = jobId, JobName = jobName,
            Conclusion = conclusion, Timestamp = DateTime.UtcNow.ToString("O")
        };
        var json = JsonSerializer.Serialize(alert, GitHubApiJsonContext.Safe.CiAlertDto);
        var key = $"gh:ci_alert:{runId}:{jobId}:{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        var value = Encoding.UTF8.GetBytes(json);
        await _cacheService.WriteAlertAsync(key, value, ct).ConfigureAwait(false);
        _logger?.LogDebug("CI 告警通知已写入 LSM: run={RunId} job={JobId}", runId, jobId);
    }

    /// <summary>
    /// 构建 Run 等待结果摘要 — 包含 conclusion、耗时、轮询次数、run 详情关键字段
    /// </summary>
    private static string BuildRunWaitSummary(string runJson, string runId, int pollCount, long elapsedMs) {
        var sb = new StringBuilder(256);
        sb.AppendLine($"轮询次数: {pollCount}, 耗时: {elapsedMs / 1000}s");
        try {
            var run = JsonSerializer.Deserialize(runJson, GitHubApiJsonContext.Safe.RunDetailResponse);
            var conclusion = run?.Conclusion ?? "unknown";
            var htmlUrl = run?.HtmlUrl ?? "";
            var severity = CiJobSeverityExtensions.FromConclusion(conclusion);
            var displayConclusion = severity switch {
                CiJobSeverity.Success   => "✅ success",
                CiJobSeverity.Failure   => "❌ failure",
                CiJobSeverity.Cancelled => "🚫 cancelled",
                CiJobSeverity.TimedOut  => "⏱ timed_out",
                CiJobSeverity.Skipped   => "➖ " + conclusion,
                CiJobSeverity.Warning   => "⚠ " + conclusion,
                _ => conclusion,
            };
            sb.AppendLine($"结论: {displayConclusion}");
            if (!string.IsNullOrEmpty(htmlUrl)) sb.Append($"URL: {htmlUrl}");
        } catch (JsonException) {
            sb.Append(runJson);
        }
        return sb.ToString();
    }
}
