namespace McpToolDispatch;

/// <summary>GitHub Actions Run 工具 — run download/delete/watch/ci-alerts。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 下载 Run artifact — 列出 artifacts 后下载匹配的 zip 文件，支持名称过滤
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRunDownload, "下载 Run artifact(zip 文件,支持名称过滤)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhRunDownloadAsync(
        [McpToolParameter(WellKnownParam.RunId)] string run_id,
        [McpToolParameter("保存目录", Required = true)] string dir,
        [McpToolParameter("artifact 名称过滤(可选,支持 * 通配,默认下载全部)", Required = false)] string? name = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, run_id, cancellationToken).ConfigureAwait(false);
            if (runIdError is not null) return runIdError;
            var artifactsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}/artifacts", ct: cancellationToken).ConfigureAwait(false);
            if (!artifactsResult.Success) return Fail(artifactsResult.Error);

            List<(string artifactName, long artifactId)> artifacts;
            try {
                var artsResp = JsonSerializer.Deserialize(artifactsResult.Body, GitHubApiJsonContext.Safe.RunArtifactListResponse);
                artifacts = [];
                if (artsResp is not null) {
                    foreach (var art in artsResp.Artifacts) {
                        if (string.IsNullOrEmpty(art.Name) || art.Id.Value == 0) continue;
                        if (!string.IsNullOrWhiteSpace(name) && !SimpleMatchArtifact(name, art.Name)) continue;
                        artifacts.Add((art.Name, art.Id.Value));
                    }
                }
            } catch (Exception ex) { return Fail($"解析 artifact 列表失败: {ex.Message}"); }

            if (artifacts.Count == 0) return Fail($"Run {resolvedRunId} 没有匹配的 artifact{(string.IsNullOrWhiteSpace(name) ? "" : $" (name={name})")}");

            _fs.CreateDirectory(dir);

            var dlResults = new (string artifactName, bool Success, string? Error)[artifacts.Count];
            var nextDownloadIndex = -1;

            async Task DownloadWorkerAsync() {
                while (true) {
                    var index = Interlocked.Increment(ref nextDownloadIndex);
                    if (index >= artifacts.Count) return;
                    var art = artifacts[index];
                    var filePath = _fs.CombinePath(dir, $"{art.artifactName}.zip");
                    try {
                        var dlResult = await client.DownloadArtifactAsync(owner, repoName, art.artifactId, filePath, cancellationToken).ConfigureAwait(false);
                        dlResults[index] = (art.artifactName, dlResult.Success, dlResult.Error);
                    } catch (Exception ex) {
                        dlResults[index] = (art.artifactName, false, ex.Message);
                    }
                }
            }

            // 并行策略来自 gh 流水线策略(artifact_workers=0 → 全部 artifact 同时下载,不再固定 4)
            var downloadWorkerCount = GhLogPipelinePolicy.Default.ResolveArtifactWorkers(artifacts.Count);
            await Task.WhenAll(Enumerable.Range(0, downloadWorkerCount).Select(_ => DownloadWorkerAsync())).ConfigureAwait(false);

            var sb = new StringBuilder();
            var successCount = 0;
            var failCount = 0;
            foreach (var (artName, success, error) in dlResults) {
                if (success) {
                    successCount++;
                    sb.AppendLine($"[OK] {artName}.zip");
                } else {
                    failCount++;
                    sb.AppendLine($"[FAIL] {artName}: {error}");
                }
            }
            sb.AppendLine();
            sb.Append($"汇总: {successCount} 成功, {failCount} 失败, 共 {artifacts.Count} 个 artifact");
            return failCount == 0 ? Ok(sb.ToString(), $"Run {resolvedRunId} artifact 下载完成:") : Fail(sb.ToString());
        }).ConfigureAwait(false);

    /// <summary>
    /// 简单通配符匹配 — 支持 * 通配（用于 artifact 名称过滤）
    /// </summary>
    private static bool SimpleMatchArtifact(string pattern, string name) {
        if (string.IsNullOrEmpty(pattern)) return true;
        if (pattern == "*") return true;
        if (!pattern.Contains('*')) return name == pattern;
        var regexPattern = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(name, regexPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    /// <summary>
    /// 删除 Actions Run — 调 REST API DELETE
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRunDelete, "删除 Actions Run", "github")]
    public async Task<ToolResult> GhRunDeleteAsync(
        [McpToolParameter(WellKnownParam.RunId)] string run_id,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, run_id, cancellationToken).ConfigureAwait(false);
            if (runIdError is not null) return runIdError;
            var result = await client.SendAsync(HttpMethod.Delete, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}", ct: cancellationToken).ConfigureAwait(false);
            return result.Success ? OkBrief(result.Body, $"已删除 Run {resolvedRunId}") : Fail(result.Error);
        }).ConfigureAwait(false);

    /// <summary>
    /// 观察 Run 直到完成 — 轮询 GET /actions/runs/{id} 直到 status=completed，显示进度
    /// <para>--compact 只显示相关/失败步骤；--exit-status 失败时返回错误；--interval 刷新间隔(初始,指数退避)</para>
    /// <para>轮询纪律: 指数退避(初始×1.5,上限 60s)+总超时(默认 1800s)+瞬态/限流退避等待。
    /// 不再固定 3s 高频轮询——多进程叠加会触发 GitHub IP 级 abuse detection 连累同机浏览器。</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhRunWatch, "观察 Run 直到完成(指数退避轮询+进度)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhRunWatchAsync(
        [McpToolParameter(WellKnownParam.RunId)] string run_id,
        [McpToolParameter("初始刷新间隔秒数(默认 5,指数退避×1.5上限60s)", Required = false)] int? interval = null,
        [McpToolParameter("compact=true 只显示相关/失败步骤", Required = false)] bool? compact = null,
        [McpToolParameter("exit_status=true 失败时返回错误", Required = false)] bool? exit_status = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, run_id, cancellationToken).ConfigureAwait(false);
            if (runIdError is not null) return runIdError;
            // 复用等待类工具既有参数，避免新增参数触发组织层参考页门禁；下限/上限/超时与 gh_run_wait 一致。
            var minSec = FeatureFlagCatalog.GetInt("GitHubToolHandlers.MinPollIntervalSeconds");
            var maxSec = FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitMaxPollIntervalSeconds");
            var defaultSec = FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitDefaultPollIntervalSeconds");
            var intervalSec = Math.Clamp(interval is > 0 ? interval.Value : defaultSec, minSec, maxSec);
            var timeoutSec = FeatureFlagCatalog.GetInt("GitHubToolHandlers.WaitDefaultTimeoutSeconds");
            var sb = new StringBuilder(512);
            string? finalStatus = null;
            string? finalConclusion = null;
            var startTime = Environment.TickCount64;
            var tracker = GhTimingTracker.CurrentTimer.Value;
            var prevCacheDisabled = tracker?.CacheDisabled ?? false;
            if (tracker is not null) tracker.CacheDisabled = true;
            try {
                while (true) {
                    var elapsedSec = (Environment.TickCount64 - startTime) / 1000;
                    if (elapsedSec >= timeoutSec) return Ok(sb.ToString(), $"⚠ Run {resolvedRunId} watch 超时({timeoutSec}s)");
                    var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}", ct: cancellationToken).ConfigureAwait(false);
                    if (!result.Success) {
                        // 瞬态(传输层失败/408/425/5xx/429/限流 403) 退避等待后重试，不因一次抖动终结守候；
                        // 与 GitHubRunPoller.ClassifyApiFailure 共用 GitHubApiFailures 判据（DSG064 D1），
                        // 非限流 403 等确定性失败走终态，不再被当成限流空转。
                        if (GitHubApiFailures.IsTransientResponse(result)) {
                            sb.AppendLine($"[{DateTime.Now:HH:mm:ss}] ⚠ 请求受限/瞬态失败(HTTP {result.StatusCode})，退避 {intervalSec}s 后重试");
                            if (!await WatchDelayAsync(intervalSec * 1000, cancellationToken).ConfigureAwait(false)) return Ok(sb.ToString(), "Run watch 已取消");
                            intervalSec = (int)Math.Min(intervalSec * 1.5, maxSec);
                            continue;
                        }
                        return FailFromResponse(result);
                    }
                    try {
                        var run = JsonSerializer.Deserialize(result.Body, GitHubApiJsonContext.Safe.RunDetailResponse);
                        var status = run?.Status ?? "";
                        var conclusion = run?.Conclusion ?? "";
                        var displayTitle = run?.DisplayTitle ?? "";
                        sb.AppendLine($"[{DateTime.Now:HH:mm:ss}] {status}{(string.IsNullOrEmpty(conclusion) ? "" : $" / {conclusion}")} — {displayTitle}");
                        if (status == "completed") { finalStatus = status; finalConclusion = conclusion; break; }
                    } catch (JsonException) {
                        return Fail($"解析 Run 响应失败: {result.Body[..Math.Min(200, result.Body.Length)]}");
                    }
                    if (!await WatchDelayAsync(intervalSec * 1000, cancellationToken).ConfigureAwait(false)) return Ok(sb.ToString(), "Run watch 已取消");
                    intervalSec = (int)Math.Min(intervalSec * 1.5, maxSec);
                }
                var failed = finalConclusion == "failure";
                if (failed) {
                    // DSG064 P8：CI 失败默认把失败 job 日志并行落盘并提示 AI 直接读文件。
                    var logBundle = await BuildCiFailureLogsSectionAsync(
                        owner, repoName, resolvedRunId ?? run_id, common?.WorkingDir, null, cancellationToken).ConfigureAwait(false);
                    if (logBundle.Length > 0) sb.AppendLine(logBundle);
                }
                if (failed && exit_status == true) return Fail(sb.ToString());
                return Ok(sb.ToString(), $"Run {resolvedRunId} 已完成: {finalConclusion}");
            } finally {
                if (tracker is not null) tracker.CacheDisabled = prevCacheDisabled;
            }
        }).ConfigureAwait(false);

    /// <summary>watch 退避等待 — 取消返回 false，正常返回 true（统一两处 Delay 的取消语义）</summary>
    private static async Task<bool> WatchDelayAsync(int delayMs, CancellationToken ct) {
        try { await Task.Delay(delayMs, ct).ConfigureAwait(false); return true; }
        catch (TaskCanceledException) { return false; }
    }

    /// <summary>
    /// 查看 CI 告警通知 — 从 LSM-Tree 范围扫描 gh:ci_alert: 前缀,返回后台监控发现的新失败 job 日志路径
    /// <para>fail-fast 后台任务发现新失败 job 时写入 LSM,AI 调本工具调阅后用 read 读日志</para>
    /// <para>利用 AI ReAct 循环:处理完第一个错误后调本工具检查是否有新错误</para>
    /// </summary>
    [McpTool(GitHubToolNameEnumConstants.GhCiAlerts, "查看后台 CI 监控告警(从 LSM 扫描 gh:ci_alert: 前缀,返回新失败 job 日志路径)", "github", ConcurrencySafe = true)]
    public async Task<ToolResult> GhCiAlertsAsync(
        [McpToolParameter("清理已读告警(从 LSM 删除已返回的告警 key)", Required = false)] bool? mark_read = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default) {
        if (_cacheService is null) return Fail("KV 存储未配置,无法读取 CI 告警");

        var alerts = new List<(byte[] Key, CiAlertDto Alert)>();
        await foreach (var (key, value) in _cacheService.ScanAlertsAsync(cancellationToken).ConfigureAwait(false)) {
            try {
                var json = Encoding.UTF8.GetString(value);
                var alert = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Safe.CiAlertDto);
                if (alert is not null) alerts.Add((key, alert));
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "解析 CI 告警失败");
            }
        }

        if (alerts.Count == 0) return Ok("无 CI 告警通知");

        var sb = new StringBuilder();
        sb.AppendLine($"📋 CI 告警通知 ({alerts.Count} 条):");
        foreach (var (_, a) in alerts) {
            sb.AppendLine($"  • Run {a.RunId} / Job #{a.JobId} {a.JobName} [{a.Conclusion}] [{a.Timestamp}]");
        }
        sb.AppendLine();
        sb.Append("💡 用 gh run view <run_id> --job <job_id> --log 从 LSM 缓存读日志(命中缓存不重新下载)");

        if (mark_read == true) {
            foreach (var (key, _) in alerts)
                await _cacheService.DeleteAlertAsync(key, cancellationToken).ConfigureAwait(false);
            sb.AppendLine();
            sb.Append($"✅ {alerts.Count} 条告警已清理(从 LSM 删除)");
        }

        return Ok(sb.ToString(), $"CI 告警: {alerts.Count} 条");
    }

    /// <summary>
    /// 动态构建失败 run 排障提示 — 解析 run list 找到失败 run,自动拉取 jobs 列表提取失败 job ID
    /// <para>减少 AI 工具调用次数: 从 3 次(run list → expand=jobs → log)减到 2 次(run list → log)</para>
    /// <para>最多展开 3 个失败 run,避免大量 API 调用</para>
    /// </summary>
    private static async Task<string> BuildDynamicFailureHintAsync(
        IGitHubApiClient client, string owner, string repoName,
        string runListJson, CancellationToken ct) {
        WorkflowRunListBriefResponse? resp;
        try {
            resp = JsonSerializer.Deserialize(runListJson, GitHubApiJsonContext.Safe.WorkflowRunListBriefResponse);
        } catch {
            return GitHubRunLogHints.RunListFailureHint;
        }
        if (resp?.WorkflowRuns is null) return GitHubRunLogHints.RunListFailureHint;

        var failedRuns = resp.WorkflowRuns
            .Where(r => string.Equals(r.Conclusion, "failure", StringComparison.OrdinalIgnoreCase))
            .Take(3)
            .ToList();
        if (failedRuns.Count == 0) return "";

        var sb = new StringBuilder(512);
        sb.Append("\n\n💡 排障步骤(失败 run 已展开,直接拉日志):\n");

        foreach (var run in failedRuns) {
            var branch = run.HeadBranch ?? "?";
            sb.Append($"❌ run {run.Id} [{branch}] #{run.RunNumber}\n");

            try {
                var jobsResult = await client.SendAsync(HttpMethod.Get,
                    $"repos/{owner}/{repoName}/actions/runs/{run.Id}/jobs",
                    paginate: true, ct: ct).ConfigureAwait(false);
                if (!jobsResult.Success) {
                    sb.Append($"  → gh_run_view run_id={run.Id} expand=failed\n");
                    continue;
                }
                var jobsResp = JsonSerializer.Deserialize(jobsResult.Body, GitHubApiJsonContext.Safe.RunJobListResponse);
                if (jobsResp?.Jobs is null) {
                    sb.Append($"  → gh_run_view run_id={run.Id} expand=failed\n");
                    continue;
                }
                var failedJobs = jobsResp.Jobs
                    .Where(j => string.Equals(j.Conclusion, "failure", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (failedJobs.Count == 0) {
                    sb.Append($"  → gh_run_view run_id={run.Id} expand=failed\n");
                    continue;
                }
                foreach (var job in failedJobs)
                    sb.Append($"  ❌ job {job.Id} [{job.Name}]\n");
                sb.Append($"  → gh_run_view run_id={run.Id} log=true job_id={failedJobs[0].Id} filter=error\n");
            } catch {
                sb.Append($"  → gh_run_view run_id={run.Id} expand=failed\n");
            }
        }

        return sb.ToString();
    }
}
