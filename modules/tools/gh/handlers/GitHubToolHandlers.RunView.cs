namespace McpToolDispatch;

/// <summary>GitHub Actions Run 工具 — run view 详情与日志。</summary>
public partial class GitHubToolHandlers {
    /// <summary>
    /// 查看 Run 详情/日志 — 支持 expand 按步骤展开（两级缓存跨进程）、filter 按标记过滤、start_line 分页续读(1-indexed)、refresh 强制刷新、web 返回 URL、attempt 指定重试次数
    /// </summary>

    [McpTool(GitHubToolNameEnumConstants.GhRunView, "查看 Run 详情/日志(expand 按步骤展开+文件级缓存跨进程,filter 按标记过滤,start_line 分页续读(1-indexed),refresh 强制刷新,web 返回 URL,attempt 指定重试次数)", "github", ConcurrencySafe = true)]
    [ToolAnchors("CI 失败", "job 日志", "run 状态", "workflow 排错", "构建失败")]
    public async Task<ToolResult> GhRunViewAsync(
        [McpToolParameter("Run ID(可选,与 pr 二选一;支持 run number 短数字自动解析)", Required = false)] string? run_id = null,
        [McpToolParameter("PR 号(可选,与 run_id 二选一;自动解析 PR 最新 run)", Required = false)] int? pr = null,
        [McpToolParameter("Job ID(可选,支持逗号分隔多个并行下载,如 123 或 123,456)", Required = false)] string? job_id = null,
        [McpToolParameter("是否拉取日志(默认 false,仅看详情)", Required = false)] bool? log = null,
        [McpToolParameter("最大日志行数(默认 200)", Required = false)] int? max_lines = null,
        [McpToolParameter(WellKnownParam.Limit)] int? limit = null,
        [McpToolParameter("跳过前 N 行(用于续读截断日志,默认 0)", Required = false)] int? skip_lines = null,
        [McpToolParameter("从第 N 行开始(1-indexed,等价 skip_lines=N-1,用于行号定位跳转)", Required = false)] int? start_line = null,
        [McpToolParameter("按步骤展开: jobs=列出job列表, steps=按job_id下载日志后列出步骤, failed=只拉失败步骤(最常用), failures=跨所有失败job批量提取测试名+错误+栈帧, step:Name=只拉指定步骤", Required = false)] string? expand = null,
        [McpToolParameter("日志过滤级别(error/warning/info/all/failed,默认 all=不过滤;failed=智能提取测试失败+Rust风格输出)", Required = false)] string? filter = null,
        [McpToolParameter("强制刷新缓存(默认 false,rerun 后用 true 避免脏数据)", Required = false)] bool? refresh = null,
        [McpToolParameter("web=true 只返回 Run 浏览器 URL", Required = false)] bool? web = null,
        [McpToolParameter("重试次数(可选,查看指定 attempt 的详情)", Required = false)] int? attempt = null,
        [McpToolParameter("log_failed=true 只拉失败步骤日志(等价于 --expand failed --log,系统 gh CLI --log-failed 缩写)。三选项区别: --log_failed=最常用(只拉失败步骤), --filter error=从全部日志过滤错误行, --expand failed=失败job汇总+各job失败步骤日志", Required = false)] bool? log_failed = null,
        [McpToolParameter("错误行上下文行数(默认 5,--log_failed/--filter error 时控制错误行前后上下文行数)", Required = false)] int? context = null,
        [McpToolParameter("跳转到第 N 行附近查看(输出该行前后各 context 行,默认 context=10)", Required = false)] int? around = null,
        [McpToolParameter("显示全部 job/check(含全部 success,默认 false 时 success 最多显示 5 个)", Required = false)] bool? all = null,
        [McpToolParameter("每个失败 job 的最大日志行数(可选,--expand failed 时控制每个 job 日志量,默认 maxLines/失败job数)", Required = false)] int? max_lines_per_job = null,
        [McpToolOptions] GitHubCommonOptions? common = null,
        CancellationToken cancellationToken = default)
        => await ExecuteGhAsync(common?.Repo, common?.WorkingDir, cancellationToken, async (client, owner, repoName) => {
            // 宽容: pr 和 run_id 二选一; pr 优先,自动解析 PR 最新 run
            var effectiveRunId = run_id;
            if (pr is not null && string.IsNullOrEmpty(run_id)) {
                effectiveRunId = await ResolveRunIdFromPrAsync(client, owner, repoName, pr.Value, cancellationToken).ConfigureAwait(false);
                if (effectiveRunId is null)
                    return Fail($"PR #{pr} 未找到对应的 CI run。可能原因: ① PR 号错误 ② PR 无关联 run(未触发 CI) ③ 仓库不存在或无权限。提示: 用 gh run list --branch <分支名> 查看 run 列表");
            }
            if (string.IsNullOrEmpty(effectiveRunId))
                return Fail("run_id 和 pr 至少提供一个。用法: gh run view <run_id> 或 gh run view --pr <PR号>");
            // 宽容: AI 可能传 run number(如 752)而非 run id(如 37663049294),自动解析
            var (resolvedRunId, runIdError) = await ResolveRunIdOrFailAsync(client, owner, repoName, effectiveRunId, cancellationToken).ConfigureAwait(false);
            if (runIdError is not null) return runIdError;
            if (web == true) {
                var runResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}", ct: cancellationToken).ConfigureAwait(false);
                if (!runResult.Success) return Fail(runResult.Error);
                var url = ExtractHtmlUrl(runResult.Body);
                return string.IsNullOrEmpty(url) ? Fail("无法从 Run 响应中解析 html_url") : Ok(url);
            }
            if (string.Equals(expand, "jobs", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(common?.JsonFields)) {
                var jobsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}/jobs",
                    query: new Dictionary<string, string> { ["per_page"] = "100" }, paginate: true, ct: cancellationToken).ConfigureAwait(false);
                if (!jobsResult.Success) return Fail(jobsResult.Error);
                return Ok(FilterJsonFields(jobsResult.Body, common.JsonFields));
            }
            // jq / json_fields: 作用于 run 详情,短路输出(与 GhRunListAsync 一致)
            if (!string.IsNullOrEmpty(common?.Jq) || !string.IsNullOrEmpty(common?.JsonFields)) {
                var detailForFormat = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs/{resolvedRunId}", ct: cancellationToken).ConfigureAwait(false);
                if (!detailForFormat.Success) return Fail(detailForFormat.Error);
                return Ok(FormatGhOutput(detailForFormat.Body, common?.Verbosity, common?.JsonFields, _ => detailForFormat.Body, jq: common?.Jq, skipLines: common?.SkipLines, startLine: common?.StartLine, toolName: "gh_run_view"));
            }
            if (log_failed == true) {
                expand = "failed";
                log = true;
            }
            return await GhRunViewCoreAsync(
                new GhRepoCtx { Client = client, Owner = owner, Repo = repoName, Ct = cancellationToken },
                new GhRunTarget { RunId = resolvedRunId ?? throw new InvalidOperationException("[gh] run id 解析失败但无错误消息"), JobId = job_id, Attempt = attempt },
                new GhLogOpts { Log = log, MaxLines = max_lines ?? limit, SkipLines = start_line.HasValue ? start_line.Value - 1 : skip_lines, Expand = expand, Filter = filter, Refresh = refresh, Verbosity = common?.Verbosity, Context = context, Around = around, All = all, MaxLinesPerJob = max_lines_per_job }
            ).ConfigureAwait(false);
        }).ConfigureAwait(false);

    /// <summary>
    /// 解析 run_id — 宽容接受 run number(短数字)自动查找对应 run id（缺陷3）
    /// <para>AI 可能用 run list 的 NUM 列(如 752)而非 ID 列(如 37663049294),先尝试直接查询,
    /// 404 且为短数字时按 run_number 搜索。</para>
    /// </summary>
    private async Task<(string? RunId, string? ApiError)> ResolveRunIdAsync(IGitHubApiClient client, string owner, string repoName, string runId, CancellationToken ct) {
        // 先尝试直接用 run_id 查询
        var direct = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs/{runId}", ct: ct).ConfigureAwait(false);
        if (direct.Success) return (runId, null);
        if (direct.StatusCode == 0) return (null, direct.Error);

        // 404 且 run_id 是短数字(看起来像 run number)时,按 run_number 搜索
        if (direct.StatusCode != 404 || !IsLikelyRunNumber(runId)) return (null, null);

        var listResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs",
            query: new Dictionary<string, string> { ["per_page"] = "100" }, ct: ct).ConfigureAwait(false);
        if (!listResult.Success) return (null, listResult.Error);

        return (FindRunIdByNumber(listResult.Body, runId, _logger), null);
    }

    /// <summary>
    /// 解析 run_id 并在失败时返回统一错误 — 消除 7 处重复的 resolve+fail 模式
    /// <para>成功返回 (resolvedId, null),失败返回 (null, errorResult)</para>
    /// </summary>
    private async Task<(string? RunId, ToolResult? Error)> ResolveRunIdOrFailAsync(
        IGitHubApiClient client, string owner, string repoName, string runId, CancellationToken ct) {
        var (resolved, apiError) = await ResolveRunIdAsync(client, owner, repoName, runId, ct).ConfigureAwait(false);
        if (apiError is not null)
            return (null, Fail(apiError));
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
    /// 从 head_sha 查最新 Actions run ID — per_page=1 取最新一条
    /// </summary>
    private async Task<string?> ResolveRunIdFromHeadShaAsync(IGitHubApiClient client, string owner, string repoName, string headSha, CancellationToken ct) {
        // 反查索引: SHA → run-id(命中则跳过 API 调用)
        var cachedRunId = await LogFilterRunner.TryGetRunIdByShaAsync(headSha, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(cachedRunId)) return cachedRunId;

        var runsResult = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repoName}/actions/runs",
            query: new Dictionary<string, string> { ["head_sha"] = headSha, ["per_page"] = "1" }, ct: ct).ConfigureAwait(false);
        if (!runsResult.Success) return null;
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
        return resolvedRunId;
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

    /// <summary>仓库上下文 — API 客户端 + 仓库标识 + 取消令牌,所有 gh 命令通用,从 ExecuteGhAsync lambda 透传</summary>
    internal sealed record GhRepoCtx {
        /// <summary>GitHub API 客户端</summary>
        public required IGitHubApiClient Client { get; init; }
        /// <summary>仓库所有者(owner)</summary>
        public required string Owner { get; init; }
        /// <summary>仓库名(repo)</summary>
        public required string Repo { get; init; }
        /// <summary>取消令牌</summary>
        public CancellationToken Ct { get; init; }
    }

    /// <summary>Run 目标标识 — Run ID + Job ID + 重试次数</summary>
    internal sealed record GhRunTarget {
        /// <summary>Run ID(已解析为真实 ID)</summary>
        public required string RunId { get; init; }
        /// <summary>Job ID(可选,支持逗号分隔多个并行下载)</summary>
        public string? JobId { get; init; }
        /// <summary>重试次数(可选,查看指定 attempt 的详情)</summary>
        public int? Attempt { get; init; }
    }

    /// <summary>日志控制选项 — 拉日志/展开/过滤/分页/刷新/输出档位</summary>
    internal sealed record GhLogOpts {
        /// <summary>是否拉取日志(默认 false,仅看详情)</summary>
        public bool? Log { get; init; }
        /// <summary>最大日志行数(默认 200)</summary>
        public int? MaxLines { get; init; }
        /// <summary>跳过前 N 行(分页续读,默认 0;等价 start_line=N+1)</summary>
        public int? SkipLines { get; init; }
        /// <summary>按步骤展开: jobs/steps/failed/step:Name</summary>
        public string? Expand { get; init; }
        /// <summary>日志过滤级别(error/warning/info/all/failed)</summary>
        public string? Filter { get; init; }
        /// <summary>强制刷新缓存(默认 false)</summary>
        public bool? Refresh { get; init; }
        /// <summary>输出档位(0=gh风格[默认] 1=精简JSON 2=完整JSON)</summary>
        public int? Verbosity { get; init; }
        /// <summary>错误行上下文行数(默认 5,--log_failed/--filter error 时控制错误行前后上下文行数)</summary>
        public int? Context { get; init; }
        /// <summary>跳转到第 N 行附近查看(输出该行前后各 context 行,默认 context=10)</summary>
        public int? Around { get; init; }
        /// <summary>显示全部 job/check(含全部 success,默认 false 时;success 最多显示 5 个)</summary>
        public bool? All { get; init; }
        /// <summary>每个失败 job 的最大日志行数(--expand failed 时控制每个 job 日志量)</summary>
        public int? MaxLinesPerJob { get; init; }
    }

    /// <summary>
    /// GhRunView 核心逻辑 — expand/filter/log 多分支调度,两级缓存(ADR 0067)
    /// </summary>
    private async Task<ToolResult> GhRunViewCoreAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts) {
        var (maxLines, skip, wantRefresh) = ResolveViewParameters(opts);
        var job_id = string.IsNullOrWhiteSpace(target.JobId) ? null : target.JobId;
        var hasFilter = GitHubRunLogFilter.TryParseLogFilter(opts.Filter, out var filterLevel) && filterLevel != GitHubLogFilter.None;
        var markers = hasFilter ? GitHubRunLogFilter.GetFilterMarkers(filterLevel) : null;

        return await DispatchRunViewMode(repo, target, opts, job_id, maxLines, skip, wantRefresh, hasFilter, filterLevel, markers).ConfigureAwait(false);
    }

    /// <summary>解析 view 参数 — --around N 调整 skip/maxLines，--refresh 强制刷新</summary>
    private static (int maxLines, int skip, bool wantRefresh) ResolveViewParameters(GhLogOpts opts) {
        var maxLines = opts.MaxLines ?? 200;
        var skip = opts.SkipLines ?? 0;
        var wantRefresh = opts.Refresh == true;
        if (opts.Around is int aroundLine && aroundLine > 0) {
            var aroundContext = opts.Context ?? 10;
            skip = Math.Max(0, aroundLine - aroundContext - 1);
            maxLines = aroundContext * 2 + 1;
        }
        return (maxLines, skip, wantRefresh);
    }

    /// <summary>调度 run view 模式 — 按优先级链式匹配，首个命中返回</summary>
    private async Task<ToolResult> DispatchRunViewMode(
        GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? job_id,
        int maxLines, int skip, bool wantRefresh, bool hasFilter,
        GitHubLogFilter filterLevel, FrozenSet<string>? markers)
        => await FilterByRegexModeAsync(repo, target, opts, job_id, maxLines, skip, wantRefresh, hasFilter).ConfigureAwait(false)
           ?? await ExpandJobsModeAsync(repo, target, opts, wantRefresh).ConfigureAwait(false)
           ?? await FilterFailedModeAsync(repo, target, opts, job_id, maxLines, skip, wantRefresh).ConfigureAwait(false)
           ?? await ExpandFailedModeAsync(repo, target, opts, job_id, maxLines, skip, wantRefresh, hasFilter, filterLevel, markers).ConfigureAwait(false)
           ?? await ExpandFailuresModeAsync(repo, target, opts, maxLines, skip, wantRefresh).ConfigureAwait(false)
           ?? await ExpandStepsModeAsync(repo, target, opts, job_id, maxLines, skip, wantRefresh, filterLevel, markers).ConfigureAwait(false)
           ?? await LogModeAsync(repo, target, opts, job_id, maxLines, skip, wantRefresh, filterLevel, markers).ConfigureAwait(false)
           ?? await DetailModeAsync(repo, target, opts, wantRefresh).ConfigureAwait(false);

    /// <summary>filter=正则表达式模式 — 非预定义级别时宽容当作正则过滤日志行</summary>
    private async Task<ToolResult?> FilterByRegexModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? job_id, int maxLines, int skip, bool wantRefresh, bool hasFilter) {
        if (string.IsNullOrWhiteSpace(opts.Filter) || hasFilter || string.Equals(opts.Filter, "failed", StringComparison.OrdinalIgnoreCase))
            return null;
        return await FilterByRegexAsync(repo, target, job_id, opts.Filter, maxLines, skip, wantRefresh).ConfigureAwait(false);
    }

    /// <summary>expand=jobs 模式 — 列出 job 列表(走 LSM 缓存,不下载日志)</summary>
    private async Task<ToolResult?> ExpandJobsModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, bool wantRefresh) {
        if (!string.Equals(opts.Expand, "jobs", StringComparison.OrdinalIgnoreCase)) return null;
        var (jobs, timeoutIds) = await GetJobsWithTimeoutIdsAsync(repo.Owner, repo.Repo, target.RunId, wantRefresh, repo.Ct).ConfigureAwait(false);
        return GitHubRunLogFetcher.FormatJobsList(jobs, target.RunId, timeoutIds, opts.All == true);
    }

    /// <summary>filter=failed 模式 — 智能过滤测试失败(状态机提取 Failed+Error+StackTrace)</summary>
    private async Task<ToolResult?> FilterFailedModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? job_id, int maxLines, int skip, bool wantRefresh) {
        if (!string.Equals(opts.Filter, "failed", StringComparison.OrdinalIgnoreCase)) return null;
        return await FilterFailedTestsAsync(repo.Owner, repo.Repo, target.RunId, job_id, maxLines, skip, wantRefresh, repo.Ct).ConfigureAwait(false);
    }

    /// <summary>expand=failed 模式 — 前置失败 job 汇总 + 按 job 分组拉失败步骤日志</summary>
    private async Task<ToolResult?> ExpandFailedModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? job_id, int maxLines, int skip, bool wantRefresh, bool hasFilter, GitHubLogFilter filterLevel, FrozenSet<string>? markers) {
        if (!string.Equals(opts.Expand, "failed", StringComparison.OrdinalIgnoreCase)) return null;
        var (jobs, timeoutIds) = await GetJobsWithTimeoutIdsAsync(repo.Owner, repo.Repo, target.RunId, wantRefresh, repo.Ct).ConfigureAwait(false);
        var failedJobs = jobs.Where(j => CiJobSeverityExtensions.FromConclusion(j.Conclusion, j.Status, timeoutIds.Contains(j.Id.Value)).IsAnomaly()).ToList();
        if (failedJobs.Count == 0) return Ok("无失败 job");

        var sb = BuildFailedJobsSummary(failedJobs, timeoutIds);
        var perJobMaxLines = opts.MaxLinesPerJob ?? Math.Max(maxLines / failedJobs.Count, 50);
        var failJobResults = await FetchFailedJobLogsParallel(repo, target.RunId, failedJobs, perJobMaxLines, skip, wantRefresh, opts.Context, markers, filterLevel).ConfigureAwait(false);
        foreach (var (job, jobText) in failJobResults) {
            if (!string.IsNullOrEmpty(jobText))
                sb.Append($"\n\n{new string('=', 60)}\n❌ {job.Name}\n{new string('=', 60)}\n{jobText}");
        }
        return Ok(sb.ToString());
    }

    /// <summary>构建失败 job 汇总头 — 让 AI 一眼看到所有失败 job 而非只看到第一个错误</summary>
    private static StringBuilder BuildFailedJobsSummary(List<RunJobItemResponse> failedJobs, HashSet<long> timeoutIds) {
        var sb = new StringBuilder($"⚠️ 失败 job 汇总({failedJobs.Count} 个,先看全貌再修,禁止只修一个就 push):");
        foreach (var job in failedJobs) {
            var severity = CiJobSeverityExtensions.FromConclusion(job.Conclusion, job.Status, timeoutIds.Contains(job.Id.Value));
            sb.Append($"\n  {severity.Marker()}  {job.Name}  [{severity.ToConclusionDisplay(job.Conclusion)}]");
        }
        if (timeoutIds.Count > 0)
            sb.Append($"\n\n⏱ 超时 job 排查(共 {timeoutIds.Count} 个): 超过 timeout-minutes 上限被 GitHub 强制取消,非手动取消(依据 check-run annotation)。用 expand=steps job_id=<超时job的ID> 看步骤日志尾部: 日志停在半截=挂死(死锁/CPU无限自旋,查被测代码防御);日志持续推进到接近上限=纯慢(拆分任务或提高 timeout)");
        return sb;
    }

    /// <summary>并行拉取各失败 job 日志(对齐 expand=failures 的 Semaphore+并行模式)</summary>
    private async Task<(RunJobItemResponse Job, string Text)[]> FetchFailedJobLogsParallel(GhRepoCtx repo, string runId, List<RunJobItemResponse> failedJobs, int perJobMaxLines, int skip, bool wantRefresh, int? contextOverride, FrozenSet<string>? markers, GitHubLogFilter filterLevel) {
        var failConcurrency = Math.Min(failedJobs.Count, GitHubRunLogFilterRunner.GetMaxConcurrency());
        var jobResults = new (RunJobItemResponse Job, string Text)[failedJobs.Count];
        var nextIndex = -1;

        async Task WorkerAsync() {
            while (true) {
                var index = Interlocked.Increment(ref nextIndex);
                if (index >= failedJobs.Count) return;
                var job = failedJobs[index];
                var jobResult = await StreamAndFilterAsync(
                    repo.Owner, repo.Repo, runId, job.Id.ToString(),
                    false, $"失败步骤({job.Name})", markers, filterLevel,
                    perJobMaxLines, repo.Ct, null, skip, wantRefresh, forceSmartStart: true, contextOverride: contextOverride).ConfigureAwait(false);
                jobResults[index] = (job, jobResult.Content.FirstOrDefault(c => !string.IsNullOrEmpty(c.Text))?.Text ?? "");
            }
        }

        var workerCount = Math.Max(1, failConcurrency);
        await Task.WhenAll(Enumerable.Range(0, workerCount).Select(_ => WorkerAsync())).ConfigureAwait(false);
        return jobResults;
    }

    /// <summary>expand=failures 模式 — 跨所有失败 job 批量提取失败测试详情</summary>
    private async Task<ToolResult?> ExpandFailuresModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, int maxLines, int skip, bool wantRefresh) {
        if (!string.Equals(opts.Expand, "failures", StringComparison.OrdinalIgnoreCase)) return null;
        return await ExtractAllFailuresAsync(repo, target.RunId, maxLines, skip, wantRefresh, repo.Ct).ConfigureAwait(false);
    }

    /// <summary>expand=steps 或 expand=step:Name 模式 — 两级缓存(ADR 0067)</summary>
    private async Task<ToolResult?> ExpandStepsModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? job_id, int maxLines, int skip, bool wantRefresh, GitHubLogFilter filterLevel, FrozenSet<string>? markers) {
        var expandStep = opts.Expand?.StartsWith("step:", StringComparison.OrdinalIgnoreCase) == true ? opts.Expand[5..].Trim() : null;
        var wantSteps = string.Equals(opts.Expand, "steps", StringComparison.OrdinalIgnoreCase);
        if (!wantSteps && expandStep is null) return null;
        return await HandleExpandStepsAsync(repo, target, opts, job_id, expandStep, wantSteps, markers, filterLevel, maxLines, skip, wantRefresh).ConfigureAwait(false);
    }

    /// <summary>log=true 模式 — REST API 日志流 + 过滤/分页</summary>
    private async Task<ToolResult?> LogModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? job_id, int maxLines, int skip, bool wantRefresh, GitHubLogFilter filterLevel, FrozenSet<string>? markers) {
        if (opts.Log != true) return null;
        return await StreamAndFilterAsync(repo.Owner, repo.Repo, target.RunId, job_id, false, "日志", markers, filterLevel, maxLines, repo.Ct, GitHubRunLogHints.LogHint, skip, wantRefresh, contextOverride: opts.Context).ConfigureAwait(false);
    }

    /// <summary>log=false 详情模式 — 获取 run 详情,根据 verbosity 选择输出格式</summary>
    private async Task<ToolResult> DetailModeAsync(GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, bool wantRefresh) {
        var detailPath = target.Attempt is not null
            ? $"repos/{repo.Owner}/{repo.Repo}/actions/runs/{target.RunId}/attempts/{target.Attempt}"
            : $"repos/{repo.Owner}/{repo.Repo}/actions/runs/{target.RunId}";
        var detailResult = await repo.Client.SendAsync(HttpMethod.Get, detailPath, ct: repo.Ct).ConfigureAwait(false);
        if (!detailResult.Success) return Fail(detailResult.Error);
        if (opts.Verbosity is null or 0)
            return Ok(await EnhanceDefaultViewWithJobsAsync(repo.Owner, repo.Repo, target.RunId, wantRefresh, detailResult.Body, repo.Ct).ConfigureAwait(false));
        return opts.Verbosity switch {
            2 => Ok(detailResult.Body),
            1 => Ok(FilterJsonFields(detailResult.Body, "id,name,head_branch,head_sha,status,conclusion,run_number,event,created_at,updated_at,html_url,display_title")),
            _ => Ok(GitHubRunViewSummarizer.SummarizeRunView(detailResult.Body))
        };
    }

    /// <summary>
    /// 构建失败 job 汇要 — expand=failed 时前置显示,让 AI 一眼看到所有失败 job 而非只看到第一个错误
    /// <para>避免 AI 只看到第一个 chcp 错误就以为修完了,实际 24 个 job 全失败</para>
    /// </summary>
    private async Task<string?> BuildFailedJobsSummaryAsync(string owner, string repo, string runId, bool wantRefresh, CancellationToken ct) {
        try {
            var (jobs, timeoutIds) = await GetJobsWithTimeoutIdsAsync(owner, repo, runId, wantRefresh, ct).ConfigureAwait(false);
            var failedJobs = jobs
                .Where(j => CiJobSeverityExtensions.FromConclusion(j.Conclusion, j.Status, timeoutIds.Contains(j.Id.Value)).IsAnomaly())
                .ToList();
            if (failedJobs.Count == 0) return null;
            var sb = new StringBuilder($"⚠️ 失败 job 汇总({failedJobs.Count} 个,先看全貌再修,禁止只修一个就 push):");
            foreach (var job in failedJobs) {
                var severity = CiJobSeverityExtensions.FromConclusion(job.Conclusion, job.Status, timeoutIds.Contains(job.Id.Value));
                sb.Append($"\n  {severity.Marker()}  {job.Name}  [{severity.ToConclusionDisplay(job.Conclusion)}]");
            }
            return sb.ToString();
        } catch (JsonException) {
            return null;
        } catch (InvalidOperationException) {
            return null;
        }
    }

    /// <summary>
    /// 获取 job 列表 + 超时取消 ID 集合 — 组合 GetOrFetchJobsAsync + GetOrFetchTimeoutJobIdsAsync
    /// <para>超时取消判定(check-run annotation)让 cancelled 区分超时/手动取消,5 处展示消费点统一走此入口,禁止散落重复探测</para>
    /// </summary>
    private async Task<(List<RunJobItemResponse> Jobs, HashSet<long> TimeoutIds)> GetJobsWithTimeoutIdsAsync(
        string owner, string repo, string runId, bool wantRefresh, CancellationToken ct) {
        var jobs = await LogFilterRunner.GetOrFetchJobsAsync(owner, repo, runId, wantRefresh, ct).ConfigureAwait(false);
        var timeoutIds = await LogFilterRunner.GetOrFetchTimeoutJobIdsAsync(owner, repo, runId, jobs, wantRefresh, ct).ConfigureAwait(false);
        return (jobs, timeoutIds);
    }

    /// <summary>
    /// expand=failures: 跨所有失败 job 并行提取失败测试详情(测试名+错误消息+栈帧)
    /// <para>一站式排障: 不需要先 expand=jobs → expand=steps → section:error 三步</para>
    /// <para>并行下载委托给 ExtractFailuresForJobsAsync(maxConcurrency=8),handler 只格式化输出</para>
    /// </summary>
    private async Task<ToolResult> ExtractAllFailuresAsync(
        GhRepoCtx repo, string runId, int maxLines, int skip, bool wantRefresh, CancellationToken ct) {
        var (jobs, timeoutIds) = await GetJobsWithTimeoutIdsAsync(repo.Owner, repo.Repo, runId, wantRefresh, ct).ConfigureAwait(false);
        var failedJobs = jobs
            .Where(j => CiJobSeverityExtensions.FromConclusion(j.Conclusion, j.Status, timeoutIds.Contains(j.Id.Value)).IsAnomaly())
            .ToList();

        if (failedJobs.Count == 0) return Ok("没有失败 job。", $"Run {runId} 失败汇总(0 job)");

        // 并行提取所有失败 job 的测试失败信息(委托给底层统一并行基建)
        var jobIds = failedJobs.Select(j => j.Id.Value).ToArray();
        var (failuresByJob, timing) = await LogFilterRunner.ExtractFailuresForJobsAsync(
            repo.Owner, repo.Repo, runId, jobIds, GitHubRunLogFilterRunner.GetMaxConcurrency(), wantRefresh, ct).ConfigureAwait(false);

        // 格式化输出(按原始 job 顺序)
        var sb = new StringBuilder();
        var totalFailures = 0;
        var shown = 0;

        foreach (var job in failedJobs) {
            if (shown >= maxLines) break;
            shown++;

            var failures = failuresByJob[job.Id.Value];
            var severity = CiJobSeverityExtensions.FromConclusion(job.Conclusion, job.Status, timeoutIds.Contains(job.Id.Value));
            var marker = severity.Marker();

            if (failures.Count == 0) {
                sb.Append($"{marker} {job.Name}  [{severity.ToConclusionDisplay(job.Conclusion)}]\n");
                sb.Append("  └─ (无测试失败标记,可能是构建错误或 Permission denied)\n\n");
                continue;
            }

            totalFailures += failures.Count;
            sb.Append($"{marker} {job.Name}  ({failures.Count} 个失败测试)\n");
            foreach (var f in failures) {
                var testName = GitHubRunLogFilterRunner.TestFailureInfo.ExtractTestName(f.TestLine);
                sb.Append($"  └─ {testName ?? f.TestLine.Trim()}\n");
                if (f.ErrorMessageLines.Count > 0) {
                    sb.Append($"     错误: {f.ErrorMessageLines[0]}\n");
                }
                if (f.StackTraceLines.Count > 0) {
                    var firstStack = f.StackTraceLines[0].Trim();
                    if (!string.IsNullOrEmpty(firstStack))
                        sb.Append($"     栈帧: {firstStack}\n");
                }
                sb.Append('\n');
            }
        }

        if (shown < failedJobs.Count)
            sb.Append($"\n... [共 {failedJobs.Count} 个失败 job,显示前 {shown} 个,用 max_lines={maxLines + 50} 查看更多]\n");

        sb.Append($"\n⏱️ 计时: {timing}\n");
        sb.Append($"\n💡 排障命令:\n");
        sb.Append($"  jcc gh run view {runId} --expand steps job_id=<job_id>  # 查看指定 job 步骤\n");
        sb.Append($"  jcc gh run view {runId} --filter failed job_id=<job_id>  # 查看指定 job 失败测试\n");

        var prefix = $"Run {runId} 失败汇总({failedJobs.Count} job, {totalFailures} 失败测试)";
        return Ok(sb.ToString(), prefix);
    }

    /// <summary>
    /// 处理 expand=steps / expand=step:Name 分支 — 两级缓存(ADR 0067),从 GhRunViewCoreAsync 提取以扁平化嵌套。
    /// </summary>
    private async Task<ToolResult> HandleExpandStepsAsync(
        GhRepoCtx repo, GhRunTarget target, GhLogOpts opts, string? jobId,
        string? expandStep, bool wantSteps,
        FrozenSet<string>? markers, GitHubLogFilter filterLevel,
        int maxLines, int skip, bool wantRefresh) {
        // expand=steps 必须带 job_id(诱导式: 先 expand=jobs 看列表,再按需下载)
        if (wantSteps && string.IsNullOrWhiteSpace(jobId))
            return Ok("expand=steps 需要指定 job_id 参数。\n\n💡 操作步骤:\n1. 先用 expand=jobs 查看 job 列表(获取 job ID 和状态)\n2. 再用 expand=steps job_id=123 下载指定 job 日志并查看步骤列表\n3. 支持逗号分隔多个 job_id 并行下载,如 job_id=123,456", "提示:");

        // 解析 /section:Type 后缀
        string? sectionType = null;
        if (expandStep is not null) {
            var (parsedStep, parsedType) = TryParseSectionType(expandStep);
            expandStep = parsedStep;
            sectionType = parsedType;
        }

        // expand=step:Name/section:Type: 从 Level2 内容缓存读取(ADR 0067)
        if (expandStep is not null && sectionType is not null)
            return await GetSectionContentAsync(repo.Owner, repo.Repo, target.RunId, jobId, expandStep, sectionType, wantRefresh, filterLevel, maxLines, skip, repo.Ct).ConfigureAwait(false);

        // 其余情况(expand=steps 或 expand=step:Name): 从 Level1 摘要缓存读取
        var summary = await GetOrFetchSummaryAsync(repo.Owner, repo.Repo, target.RunId, jobId, wantRefresh, repo.Ct).ConfigureAwait(false);
        if (summary is null) return Fail("日志拉取失败");

        // expand=steps: 返回步骤列表(有 error 的步骤标 ❌)
        if (wantSteps)
            return await BuildStepsListResultAsync(repo, target.RunId, jobId, summary).ConfigureAwait(false);

        // expand=step:Name: 返回 section 摘要(Level 2,ADR 0067)
        if (expandStep is not null)
            return BuildStepSectionResult(summary, expandStep, target.RunId);

        return Fail($"不支持的 expand 模式: {opts.Expand}");
    }

    /// <summary>
    /// 构建步骤列表结果 — 日志下载失败时回退到 API job 详情(ADR 0067)。
    /// <para>缺陷6: 正常路径也用 API conclusion 标记失败步骤,不只依赖日志文本解析</para>
    /// </summary>
    private async Task<ToolResult> BuildStepsListResultAsync(GhRepoCtx repo, string runId, string? jobId, RunLogSummary summary) {
        // 日志下载失败(cancelled job 等)时回退到 API job 详情
        var fallback = await TryGetStepsFromApiFallbackAsync(repo, runId, jobId, summary).ConfigureAwait(false);
        if (fallback is not null) return fallback;
        // 缺陷6: 尝试用 API 获取步骤 conclusion,补充日志解析可能漏标的失败步骤
        var apiConclusions = await GetStepConclusionsFromApiAsync(repo.Client, repo.Owner, repo.Repo, jobId, repo.Ct).ConfigureAwait(false);
        var stepsText = summary.StepLineCounts
            .OrderByDescending(kvp => kvp.Value)
            .Select(kvp => {
                var hasError = summary.SectionCounts.TryGetValue(kvp.Key, out var secs)
                    && secs.TryGetValue(RunLogCache.SectionError, out _);
                // API conclusion 优先: failure/cancelled/timed_out 也标 ❌
                if (apiConclusions is not null && apiConclusions.TryGetValue(kvp.Key, out var conclusion)) {
                    hasError = hasError || CiJobSeverityExtensions.FromConclusion(conclusion).IsAnomaly();
                }
                var marker = hasError ? "❌ " : "   ";
                return $"  {marker}{kvp.Value,6} 行  {kvp.Key}";
            });
        return Ok(string.Join('\n', stepsText) + GitHubRunLogHints.StepsHint, $"Run {runId} 步骤列表({summary.StepLineCounts.Count} 步骤,缓存于 {summary.CachedAt:HH:mm:ss}):");
    }

    /// <summary>从 API 获取步骤名→conclusion 映射(缺陷6: 补充日志解析漏标的失败步骤)</summary>
    private static async Task<Dictionary<string, string>?> GetStepConclusionsFromApiAsync(IGitHubApiClient client, string owner, string repo, string? jobId, CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(jobId)) return null;
        var result = await client.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/jobs/{jobId}", ct: ct).ConfigureAwait(false);
        if (!result.Success) return null;
        try {
            using var doc = JsonDocument.Parse(result.Body);
            if (!doc.RootElement.TryGetProperty("steps", out var steps)) return null;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var step in steps.EnumerateArray()) {
                var name = step.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var conclusion = step.TryGetProperty("conclusion", out var c) ? c.GetString() ?? "" : "";
                if (!string.IsNullOrEmpty(name))
                    map[name] = conclusion;
            }
            return map;
        } catch (JsonException) {
            return null;
        } catch (InvalidOperationException) {
            return null;
        }
    }

    /// <summary>
    /// 优化D1: 默认模式增强 — run 失败/进行中时,并行调 jobs API 附加失败 job 列表+"尚未拉取"提示
    /// <para>渐进式披露: 首次 view 就置顶错误,AI 无需再调 expand=jobs→expand=failed 两步</para>
    /// <para>run 成功时不附加,保持简洁;verbosity=2/1 不附加(保持原始 JSON/精简格式)</para>
    /// </summary>
    private async Task<string> EnhanceDefaultViewWithJobsAsync(
        string owner, string repo, string runId, bool wantRefresh,
        string runDetailJson, CancellationToken ct) {
        var baseSummary = GitHubRunViewSummarizer.SummarizeRunView(runDetailJson);

        string? status, conclusion;
        try {
            var runDetail = JsonSerializer.Deserialize(runDetailJson, GitHubApiJsonContext.Safe.RunDetailResponse);
            status = runDetail?.Status;
            conclusion = runDetail?.Conclusion;
        } catch (JsonException ex) {
            _logger?.LogWarning(ex, "解析 run 详情 JSON 失败(status/conclusion),返回基础摘要");
            return baseSummary;
        }

        // 成功的 run 不附加(保持简洁)
        var isFailed = CiJobSeverityExtensions.FromConclusion(conclusion).IsAnomaly();
        var isInProgress = string.Equals(status, "in_progress", StringComparison.OrdinalIgnoreCase);
        if (!isFailed && !isInProgress) return baseSummary;

        // 通过 LogFilterRunner 获取 job 列表(走 LSM 缓存,避免重复 API 调用) + 超时取消判定
        var (jobsResp, timeoutIds) = await GetJobsWithTimeoutIdsAsync(owner, repo, runId, wantRefresh, ct).ConfigureAwait(false);

        var jobs = new List<(long id, string name, string status, string conclusion, bool isTimeout)>();
        foreach (var job in jobsResp) {
            var name = string.IsNullOrEmpty(job.Name) ? "unknown" : job.Name;
            var s = string.IsNullOrEmpty(job.Status) ? "?" : job.Status;
            var c = job.Conclusion ?? "";
            jobs.Add((job.Id.Value, name, s, c, timeoutIds.Contains(job.Id.Value)));
        }

        if (jobs.Count == 0) return baseSummary;

        var anomalyJobs = jobs.Where(j => CiJobSeverityExtensions.FromConclusion(j.conclusion, j.status, j.isTimeout).IsAnomaly()).ToList();
        var pendingJobs = jobs.Where(j => CiJobSeverityExtensions.FromConclusion(j.conclusion, j.status, j.isTimeout) == CiJobSeverity.Pending).ToList();
        // 无异常 job 时不需要附加(全部成功但 run 还在 in_progress 的情况已由 isInProgress 拦截)
        if (anomalyJobs.Count == 0 && pendingJobs.Count == 0) return baseSummary;

        var sb = new StringBuilder(baseSummary);
        sb.Append('\n').Append('\n');

        // 状态机: 按 severity 分组,异常(错误>超时>取消)在前,进行中在后 — 超时取消升级为 ⏱ TimedOut 优先冒泡
        var grouped = jobs
            .Select(j => (j.id, j.name, j.conclusion, severity: CiJobSeverityExtensions.FromConclusion(j.conclusion, j.status, j.isTimeout)))
            .Where(j => j.severity.IsAnomaly() || j.severity == CiJobSeverity.Pending)
            .OrderBy(j => j.severity.SortKey())
            .GroupBy(j => j.severity)
            .ToList();
        foreach (var group in grouped) {
            var marker = group.Key.Marker();
            var label = group.Key switch {
                CiJobSeverity.Failure   => "失败",
                CiJobSeverity.TimedOut  => "超时",
                CiJobSeverity.Cancelled => "取消",
                CiJobSeverity.Pending   => "进行中",
                _                       => "其他",
            };
            sb.Append($"{marker} {label} Job ({group.Count()} 个):\n");
            foreach (var item in group)
                sb.Append($"  {marker} {item.id,15}  {item.name}\n");
        }

        var timeoutCount = jobs.Count(j => CiJobSeverityExtensions.FromConclusion(j.conclusion, j.status, j.isTimeout) == CiJobSeverity.TimedOut);
        if (timeoutCount > 0)
            sb.Append($"\n⏱ 超时 job 排查(共 {timeoutCount} 个): 超过 timeout-minutes 上限被 GitHub 强制取消,非手动取消(依据 check-run annotation)。用 expand=steps job_id=<超时job的ID> 看步骤日志尾部: 日志停在半截=挂死(死锁/CPU无限自旋,查被测代码防御);日志持续推进到接近上限=纯慢(拆分任务或提高 timeout)\n");

        sb.Append("\n📋 日志尚未拉取(按需阅读):\n");
        if (anomalyJobs.Count > 0)
            sb.Append("  expand=failed     → 直接拉异常步骤日志(含 failure+timed_out+cancelled,量少,推荐)\n");
        sb.Append("  expand=jobs       → 查看全部 job 列表\n");
        if (anomalyJobs.Count > 0)
            sb.Append($"  expand=steps job_id={anomalyJobs[0].id}  → 查看指定 job 步骤\n");

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 解析 expandStep 中的 /section:Type 后缀 — 返回 (不含后缀的 expandStep, sectionType)
    /// </summary>
    private ToolResult BuildStepSectionResult(RunLogSummary summary, string expandStep, string run_id) {
        if (!summary.SectionCounts.TryGetValue(expandStep, out var secs)) {
            var fuzzy = GitHubRunStepExtractor.TryFuzzyMatchStepName(summary.SectionCounts.Keys, expandStep);
            if (fuzzy is null)
                return Ok($"未找到步骤 '{expandStep}'，可用步骤: {string.Join(", ", summary.SectionCounts.Keys)}");
            expandStep = fuzzy;
            secs = summary.SectionCounts[fuzzy];
        }
        var summaryText = secs
            .OrderBy(kvp => GitHubRunLogFilter.SectionOrder(kvp.Key))
            .Select(kvp => $"  {kvp.Key,-8} {kvp.Value,5} 行  (用 expand=step:{expandStep}/section:{kvp.Key} 查看)");
        return Ok(string.Join('\n', summaryText) + GitHubRunLogHints.SectionHint, $"Run {run_id} 步骤:{expandStep} sections({secs.Count} 类):");
    }

    private static (string? ExpandStep, string? SectionType) TryParseSectionType(string expandStep) {
        var sectionIdx = expandStep.IndexOf("/section:", StringComparison.OrdinalIgnoreCase);
        if (sectionIdx < 0) return (expandStep, null);
        var sectionType = expandStep[(sectionIdx + 9)..].Trim();
        return (expandStep[..sectionIdx].Trim(), sectionType);
    }

    /// <summary>
    /// 获取指定步骤 section 的日志内容 — 从 Level2 内容缓存读取,应用过滤/分页/提示
    /// </summary>
    private async Task<ToolResult> GetSectionContentAsync(
        string owner, string repo, string runId, string? jobId, string expandStep, string sectionType,
        bool wantRefresh, GitHubLogFilter filterLevel, int maxLines, int skip, CancellationToken ct) {
        var sectionLines = await GetOrFetchSectionAsync(owner, repo, runId, jobId, expandStep, sectionType, wantRefresh, ct).ConfigureAwait(false);
        if (sectionLines is null)
            return Ok($"未找到步骤 '{expandStep}' 或 section '{sectionType}'，建议先 expand=step:{expandStep} 查看 section 摘要");

        var (secText, secHasMore) = GitHubRunLogFilter.SkipAndTruncate(sectionLines, maxLines, skip, _compactLinePrefix);
        if (secHasMore)
            secText += GitHubRunLogHints.TruncatedHint;
        if (GitHubRunLogFilter.HasNoStackTrace(secText))
            secText += GitHubRunLogHints.NoStackTraceHint;
        var secPrefix = GitHubRunLogFilter.BuildPrefix(runId, $"步骤:{expandStep}/section:{sectionType}", filterLevel, sectionLines.Count);
        return Ok(secText, secPrefix);
    }

    /// <summary>
    /// 列出 Run 下的所有 job(不下载日志,轻量 API 调用) — 诱导式 drill-down 第一步
    /// <para>返回 job ID/名称/状态/结论,AI 选择目标 job 后用 expand=steps job_id=xxx 按需下载</para>
    /// </summary>
    private Task<ToolResult> ListJobsAsync(IGitHubApiClient client, string owner, string repo, string runId, CancellationToken ct)
        => _logFetcher.ListJobsAsync(client, owner, repo, runId, ct);

    /// <summary>
    /// 正则表达式过滤日志行 — 当 filter 不是预定义级别(error/warning/info/all/failed)时宽容当作正则匹配
    /// <para>架构统一: 直接用日志流(先入库 LSM 缓存再流式正则),不通过 StreamAndFilterAsync 间接获取文本</para>
    /// <para>宽容: bash 转义的 \| 自动转为 | (或操作符)</para>
    /// <para>超时保护: 5 秒正则超时,避免恶意正则导致卡死</para>
    /// </summary>
    private async Task<ToolResult> FilterByRegexAsync(GhRepoCtx repo, GhRunTarget target, string? jobId, string filter, int maxLines, int skip, bool wantRefresh) {
        var pattern = filter.Replace("\\|", "|");
        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(5));
        var logLines = GetLogStreamAsync(repo.Owner, repo.Repo, target.RunId, jobId, false, wantRefresh, repo.Ct);
        var matched = new List<string>(maxLines);
        var skipped = 0;
        var lineNumber = 0;
        await foreach (var line in logLines.ConfigureAwait(false)) {
            lineNumber++;
            if (!regex.IsMatch(line)) continue;
            if (skipped < skip) { skipped++; continue; }
            matched.Add(LineNumberFormatter.Format(lineNumber, GitHubRunLogText.StripLogTimestamp(line), _compactLinePrefix));
            if (matched.Count >= maxLines) break;
        }
        if (matched.Count == 0) {
            return Ok(skip > 0
                ? $"未匹配到更多行(已跳过 {skip} 行)"
                : $"正则 '{filter}' 未匹配到任何日志行。可能原因: ① 正则表达式错误 ② 日志中无匹配内容。提示: 用 --filter error 查看错误标记行,或 --expand failed 智能定位失败步骤",
                $"正则过滤 '{filter}' 匹配 0 行:");
        }
        var sb = new StringBuilder(string.Join('\n', matched));
        if (matched.Count >= maxLines)
            sb.Append($"\n… 可能还有更多匹配行(用 start_line={skip + maxLines + 1} 续读)");
        return Ok(sb.ToString(), $"正则过滤 '{filter}' 匹配 {matched.Count} 行(显示 {matched.Count} 行):");
    }


    /// <summary>
    /// 从 LSM 缓存读取日志并解析为 RunLogSummary — 复用 LSM 日志缓存,实时解析
    /// <para>替代旧 GitHubRunLogCache(MemoryCache+文件三级缓存),日志已在 LSM 中解析是纯 CPU</para>
    /// </summary>
    private Task<RunLogSummary?> GetOrFetchSummaryAsync(string owner, string repo, string runId, string? jobId, bool refresh, CancellationToken ct)
        => LogFilterRunner.GetOrFetchSummaryAsync(owner, repo, runId, jobId, refresh, ct);

    /// <summary>
    /// 从 LSM 缓存读取日志并解析指定 section 的行列表 — 复用 LSM 日志缓存,实时解析
    /// </summary>
    private Task<List<string>?> GetOrFetchSectionAsync(
        string owner, string repo, string runId, string? jobId, string stepName, string sectionType,
        bool refresh, CancellationToken ct)
        => LogFilterRunner.GetOrFetchSectionAsync(owner, repo, runId, jobId, stepName, sectionType, refresh, ct);



    /// <summary>
    /// 获取指定 Run 中所有失败 job 的日志 — 逐行 yield(合并多个 job 日志)
    /// <para>用于 expand=failed 模式,只拉 conclusion=failure 的 job 日志</para>
    /// </summary>
    private IAsyncEnumerable<string> GetFailedJobLogsAsync(
        string owner, string repo, string runId, bool wantRefresh,
        CancellationToken ct)
        => LogFilterRunner.GetFailedJobLogsAsync(owner, repo, runId, wantRefresh, ct);
    /// <summary>
    /// 智能过滤测试失败行 — 状态机提取 Failed + Error Message + Stack Trace,Rust 风格输出
    /// <para>状态机: Normal → InFailedTest(遇到 Failed/[FAIL]) → InErrorMessage(Error Message:) → InStackTrace(Stack Trace:) → Normal</para>
    /// <para>输出: 每个失败测试用 --> line N 指示, | 管道符标注日志行, = 总结行</para>
    /// </summary>
    private Task<ToolResult> FilterFailedTestsAsync(
        string owner, string repo, string runId, string? jobId,
        int maxLines, int skipLines, bool wantRefresh, CancellationToken ct)
        => LogFilterRunner.FilterFailedTestsAsync(owner, repo, runId, jobId, maxLines, skipLines, wantRefresh, ct);

    /// <summary>
    /// 流式拉取 + 过滤 + 分页跳过 — 全部日志源走 LSM 缓存,wantRefresh=true 跳过缓存读
    /// <para>日志源: failedOnly=true → 失败 job 日志; jobId 有值 → 单 job 日志; 否则 → 整个 run 日志</para>
    /// </summary>
    private Task<ToolResult> StreamAndFilterAsync(
        string owner, string repo, string runId, string? jobId, bool failedOnly,
        string scope, FrozenSet<string>? markers, GitHubLogFilter? filterLevel,
        int maxLines, CancellationToken ct, string? hint = null, int skipLines = 0, bool wantRefresh = false,
        bool forceSmartStart = false, int? contextOverride = null)
        => LogFilterRunner.StreamAndFilterAsync(owner, repo, runId, jobId, failedOnly, scope, markers, filterLevel, maxLines, ct, hint, skipLines, wantRefresh, forceSmartStart, contextOverride);

    /// <summary>
    /// 统一日志流入口 — 委托给 LogFilterRunner.GetLogStreamAsync(架构统一: 先入库 LSM 缓存再 yield)
    /// </summary>
    private IAsyncEnumerable<string> GetLogStreamAsync(
        string owner, string repo, string runId, string? jobId, bool failedOnly, bool wantRefresh, CancellationToken ct)
        => LogFilterRunner.GetLogStreamAsync(owner, repo, runId, jobId, failedOnly, wantRefresh, ct);
}
