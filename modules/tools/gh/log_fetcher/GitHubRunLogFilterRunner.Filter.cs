internal sealed partial class GitHubRunLogFilterRunner {
    /// <summary>
    /// 从 LSM 缓存读取日志并解析为 RunLogSummary — 复用 DownloadJobsParallelAsync/GetOrFetchRunLogsAsync(LSM 缓存)
    /// <para>替代旧 GitHubRunLogCache.GetOrFetchSummaryAsync(MemoryCache+文件三级缓存)</para>
    /// <para>日志已在 LSM 中(本地磁盘),GitHubLogParser 解析是纯 CPU(O(n) 行数),无需单独缓存 summary</para>
    /// </summary>
    public async Task<RunLogSummary?> GetOrFetchSummaryAsync(
        string owner, string repo, string runId, string? jobId,
        bool wantRefresh, CancellationToken ct) {
        var (summary, _) = await ParseLogsToSummaryAsync(owner, repo, runId, jobId, wantRefresh, ct).ConfigureAwait(false);
        return summary;
    }

    /// <summary>
    /// 从 LSM 缓存读取日志并解析指定 section 的行列表 — 复用 LSM 缓存,实时解析
    /// <para>替代旧 GitHubRunLogCache.GetOrFetchSectionAsync(MemoryCache→Level1 填充→文件 raw 补填)</para>
    /// </summary>
    public async Task<List<string>?> GetOrFetchSectionAsync(
        string owner, string repo, string runId, string? jobId,
        string stepName, string sectionType,
        bool wantRefresh, CancellationToken ct) {
        var (_, sections) = await ParseLogsToSummaryAsync(owner, repo, runId, jobId, wantRefresh, ct).ConfigureAwait(false);
        if (!sections.TryGetValue(stepName, out var secs)) {
            var fuzzy = GitHubRunStepExtractor.TryFuzzyMatchStepName(sections.Keys, stepName);
            if (fuzzy is null) return null;
            stepName = fuzzy;
            secs = sections[fuzzy];
        }
        return secs.TryGetValue(sectionType, out var secLines) ? secLines : null;
    }

    /// <summary>
    /// 统一日志下载+解析 — 从 LSM 缓存读日志行,GitHubLogParser 解析为 summary + sectionContents
    /// <para>jobId 为空→整个 run 日志;jobId 有值→指定 job(s)(支持逗号分隔并行下载)</para>
    /// </summary>
    private async Task<(RunLogSummary summary, Dictionary<string, Dictionary<string, List<string>>> sections)> ParseLogsToSummaryAsync(
        string owner, string repo, string runId, string? jobId, bool wantRefresh, CancellationToken ct) {
        var summary = new RunLogSummary { RunId = runId, JobId = jobId };
        var sectionContents = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase);
        var parser = new GitHubLogParser();
        var timer = GhTimingTracker.CurrentTimer.Value;

        var logLines = GetLogStreamAsync(owner, repo, runId, jobId, false, wantRefresh, ct);

        var lineNumber = 0;
        await foreach (var line in logLines.ConfigureAwait(false)) {
            var tParse = Stopwatch.GetTimestamp();
            parser.ParseLine(line, ++lineNumber, summary, sectionContents);
            timer?.AddParse(Stopwatch.GetTimestamp() - tParse);
        }

        return (summary, sectionContents);
    }

    /// <summary>
    /// 智能过滤测试失败行 — 状态机提取 Failed + Error Message + Stack Trace,Rust 风格输出
    /// <para>状态机: Normal → InFailedTest(遇到 Failed/[FAIL]) → InErrorMessage(Error Message:) → InStackTrace(Stack Trace:) → Normal</para>
    /// <para>输出: 每个失败测试用 --> line N 指示, | 管道符标注日志行, = 总结行</para>
    /// </summary>
    public async Task<ToolResult> FilterFailedTestsAsync(
        string owner, string repo, string runId, string? jobId,
        int maxLines, int skipLines, bool wantRefresh, CancellationToken ct) {
        // 统一日志流入口 — jobId 为空时 failedOnly=true(只拉失败 job),否则按 jobId 拉指定 job
        var failedOnly = string.IsNullOrWhiteSpace(jobId);
        var logLines = GetLogStreamAsync(owner, repo, runId, jobId, failedOnly, wantRefresh, ct);

        // 状态机解析
        var failures = new List<TestFailureInfo>();
        TestFailureInfo? current = null;
        var state = LogParseState.Normal;
        var lineNumber = 0;

        await foreach (var line in logLines.ConfigureAwait(false)) {
            lineNumber++;
            string? ansiBuffer = null;
            ProcessLogLine(GitHubRunLogText.StripLogTimestamp(line.AsSpan(), ref ansiBuffer), lineNumber, ref state, ref current, failures);
        }

        if (failures.Count == 0) {
            return GitHubToolHandlers.Ok("未检测到测试失败行。尝试用 filter=error 看 ##[error] 标记,或 log=true 看完整日志。", $"Run {runId} 测试失败过滤(0 个):");
        }

        // 去重: 同一测试名可能被 [xUnit.net] [FAIL] 和 Failed 两次报告,保留有 ErrorMessage 的那个
        failures = DeduplicateFailures(failures);

        return FormatFailuresRustStyle(failures, maxLines, skipLines, runId);
    }

    /// <summary>
    /// 并行提取多个 job 的失败测试信息 — Channel 流水线模型,下载+解析重叠
    /// <para>生产者: 工作者池控制并发下载+解析,完成即推 channel</para>
    /// <para>消费者: 流式收集结果到 Dictionary,不等所有 job 完成</para>
    /// <para>计时: 返回 per-job 耗时(ms),供调用方诊断瓶颈(下载慢 vs 解析慢)</para>
    /// </summary>
    internal async Task<(Dictionary<long, List<TestFailureInfo>> results, string timing)> ExtractFailuresForJobsAsync(
        string owner, string repo, string runId, IReadOnlyList<long> jobIds,
        int maxConcurrency, bool wantRefresh, CancellationToken ct) {
        if (jobIds.Count == 0) return (new(), "");

        var channel = Channel.CreateBounded<(long jobId, List<TestFailureInfo> failures, long elapsedMs)>(new BoundedChannelOptions(256) {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        var writer = channel.Writer;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var nextJobIndex2 = new[] { -1 };

        var producerWorkerCount = Math.Clamp(maxConcurrency, 1, jobIds.Count);
        var producerTasks = Enumerable.Range(0, producerWorkerCount)
            .Select(_ => ProducerWorkerAsync(owner, repo, runId, jobIds, wantRefresh, writer, nextJobIndex2, ct))
            .ToArray();

        // 后台等待所有生产者完成后关闭 channel
        _ = FireAndForgetTask<Unit>.Run(async ct => {
            try { await Task.WhenAll(producerTasks).ConfigureAwait(false); }
            finally { writer.TryComplete(); }
        }, "gh-test-channel-close");

        // 消费者: 流式收集结果(一个 job 完成就立即入库,不等其他)
        var results = new Dictionary<long, List<TestFailureInfo>>(jobIds.Count);
        var timingSb = new StringBuilder();
        var maxMs = 0L;
        var slowJobs = new List<(long jobId, long ms)>();

        await foreach (var (jobId, failures, elapsedMs) in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) {
            results[jobId] = failures;
            if (elapsedMs > maxMs) maxMs = elapsedMs;
            if (elapsedMs > 5000) slowJobs.Add((jobId, elapsedMs));
            timingSb.Append($"job {jobId}: {elapsedMs}ms, ");
        }

        sw.Stop();
        timingSb.Append($"\n总耗时 {sw.ElapsedMilliseconds}ms, 并发 {maxConcurrency}, 最慢 job {maxMs}ms");
        if (slowJobs.Count > 0)
            timingSb.Append($", 慢 job(>5s): {string.Join(", ", slowJobs.Select(s => $"{s.jobId}={s.ms}ms"))}");

        return (results, timingSb.ToString());
    }

    // 生产者: 工作者池限流并行下载+解析,完成即推 channel(流水线: 下载完一个就推,不等其他)
    private async Task ProducerWorkerAsync(
        string owner, string repo, string runId, IReadOnlyList<long> jobIds, bool wantRefresh,
        ChannelWriter<(long jobId, List<TestFailureInfo> failures, long elapsedMs)> writer,
        int[] nextJobIndex, CancellationToken ct) {
        while (true) {
            var index = Interlocked.Increment(ref nextJobIndex[0]);
            if (index >= jobIds.Count) return;
            var jobId = jobIds[index];
            try {
                var jobSw = System.Diagnostics.Stopwatch.StartNew();
                var failures = await ExtractFailuresForJobAsync(
                    owner, repo, runId, jobId, wantRefresh, ct).ConfigureAwait(false);
                jobSw.Stop();
                await writer.WriteAsync((jobId, failures, jobSw.ElapsedMilliseconds), ct).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                // 取消: 静默退出
            } catch (Exception) {
                await writer.WriteAsync((jobId, new List<TestFailureInfo>(), -1), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 提取指定 job 的失败测试信息 — 返回结构化 TestFailureInfo 列表(供 expand=failures 聚合)
    /// <para>复用 ProcessLogLine 状态机,对单个 job 日志提取 Failed+Error+StackTrace</para>
    /// </summary>
    internal async Task<List<TestFailureInfo>> ExtractFailuresForJobAsync(
        string owner, string repo, string runId, long jobId, bool wantRefresh, CancellationToken ct) {
        var failures = new List<TestFailureInfo>();
        TestFailureInfo? current = null;
        var state = LogParseState.Normal;
        var lineNumber = 0;

        var logLines = GetLogStreamAsync(owner, repo, runId, jobId.ToString(), false, wantRefresh, ct);
        await foreach (var line in logLines.ConfigureAwait(false)) {
            lineNumber++;
            string? ansiBuffer = null;
            ProcessLogLine(GitHubRunLogText.StripLogTimestamp(line.AsSpan(), ref ansiBuffer), lineNumber, ref state, ref current, failures);
        }

        return DeduplicateFailures(failures);
    }


    /// <summary>
    /// 流式拉取 + 过滤 + 分页跳过 — 全部日志源走 LSM 缓存,wantRefresh=true 跳过缓存读
    /// <para>日志源: failedOnly=true → 失败 job 日志; jobId 有值 → 单 job 日志; 否则 → 整个 run 日志</para>
    /// </summary>
    public async Task<ToolResult> StreamAndFilterAsync(RunLogStreamRequest request, CancellationToken ct) {
        var (owner, repo, runId, jobId, failedOnly) = request.Target;
        var (scope, markers, filterLevel) = request.Filter;
        var (maxLines, hint, skipLines, wantRefresh, forceSmartStart, contextOverride) = request.Page;
        var matched = new List<string>(maxLines);
        var skipped = 0;
        var lineNumber = 0;

        // 统一日志流入口 — 先入库 LSM 缓存再 yield(架构统一)
        IAsyncEnumerable<string> logLines;
        if (failedOnly || !string.IsNullOrWhiteSpace(jobId) || long.TryParse(runId, out _)) {
            logLines = GetLogStreamAsync(owner, repo, runId, jobId, failedOnly, wantRefresh, ct);
        } else {
            return GitHubToolHandlers.Fail($"无效的 Run ID: {runId}");
        }

        // 优化B: expand=failed 无 filter 时智能定位错误行,不从 runner setup 从头开始
        // 优化C: filter=error 也走智能定位(首屏即见真正错误行),但无错误行时不回退 tail(返回空→"未匹配到任何日志行")
        // 优化E 已撤销: 指定 jobId + 无 filter 时从开头分页(用户要求第一页首行=1,每页20行按页翻)
        // forceSmartStart: expand=failed 排障模式强制 smart start(跳到错误行附近)
        var smartStartNoFilter = markers is null && (failedOnly || forceSmartStart);
        var smartStartWithErrorFilter = markers is not null && markers.Contains(CiLogAnalyzer.ErrorMarker);
        var totalLines = 0;
        if (smartStartNoFilter || smartStartWithErrorFilter) {
            var fallbackOnNoError = smartStartNoFilter;
            (matched, totalLines) = await CollectWithSmartStartAsync(logLines, maxLines, skipLines, fallbackOnNoError, ct, contextOverride).ConfigureAwait(false);
        } else {
            var reachedMax = false;
            await foreach (var line in logLines.ConfigureAwait(false)) {
                lineNumber++;
                if (reachedMax) continue;
                if (markers is not null && !LineMatchesAnyMarker(line.AsSpan(), markers))
                    continue;
                if (skipped < skipLines) { skipped++; continue; }
                matched.Add(FormatLine(lineNumber, line));
                if (matched.Count >= maxLines) reachedMax = true;
            }
            totalLines = lineNumber;
        }
        var prefix = GitHubRunLogFilter.BuildPrefix(runId, scope, filterLevel, matched.Count);
        if (matched.Count == 0) {
            var msg = skipLines > 0
                ? $"未匹配到更多日志行(已跳过 {skipLines} 行)"
                : BuildZeroMatchHint(failedOnly, scope, filterLevel, markers);
            return GitHubToolHandlers.Ok(msg, prefix);
        }
        var text = AppendStreamFilterHints(
            string.Join('\n', matched), matched.Count >= maxLines, skipLines, matched.Count, totalLines, maxLines,
            hint, failedOnly, markers);
        return GitHubToolHandlers.Ok(text, prefix);
    }

    private static string AppendStreamFilterHints(
        string text, bool reachedMax, int skipLines, int matchedCount, int totalLines, int maxLines,
        string? hint, bool failedOnly, FrozenSet<string>? markers) {
        // 达到 maxLines 说明可能还有更多行,追加续读提示
        if (reachedMax)
            text += $"\n... [显示第 {skipLines + 1}-{skipLines + matchedCount} 行/共 {totalLines} 行，用 start_line={skipLines + maxLines + 1} 续读]";
        if (hint is not null) text += hint;
        if (GitHubRunLogFilter.HasNoStackTrace(text))
            text += GitHubRunLogHints.NoStackTraceHint;
        // 优化D: 退出码矛盾检测 — Test Run Successful 但 exit code 1,提示 dotnet test slnx --filter 无匹配测试
        if (text.Contains("Test Run Successful", StringComparison.OrdinalIgnoreCase)
            && text.Contains("exit code 1", StringComparison.OrdinalIgnoreCase))
            text += "\n\n⚠️ 检测到退出码矛盾: 测试全部通过但退出码非0\n可能原因: dotnet test slnx --filter 中某些项目无匹配测试\n建议修复: 添加 -- RunConfiguration.TreatNoTestsAsSuccess=true 或改用直接指定 csproj";
        // 优化F: --log --filter error 使用时提示更高效的 --log_failed(防止 AI 重复犯错)
        if (!failedOnly && markers is not null && markers.Contains(CiLogAnalyzer.ErrorMarker))
            text += "\n\n💡 下次排障建议用 --log_failed 或 --expand failed 更高效(智能定位错误行,首屏即见根因)";
        return text;
    }

    /// <summary>
    /// 优化B: expand=failed 智能定位错误行 — 滑动窗口扫描,找到首个错误行后输出上下文+后续行
    /// <para>避免从 runner setup 从头输出,AI 首屏即可看到错误降 token</para>
    /// <para>滑动窗口: contextBefore=5 行上下文,未找到错误时按 fallbackOnNoError 决定是否回退到 tail</para>
    /// <para>fallbackOnNoError=true(--log_failed): 无错误行时回退到最后 tailFallback=20 行(至少看到尾部)</para>
    /// <para>fallbackOnNoError=false(filter=error): 收集所有错误行+各自上下文,跳过无关行;无错误行时返回空</para>
    /// </summary>
    private async Task<(List<string> matched, int totalLines)> CollectWithSmartStartAsync(
        IAsyncEnumerable<string> logLines, int maxLines, int skipLines, bool fallbackOnNoError, CancellationToken ct, int? contextOverride = null)
        => fallbackOnNoError
            ? await CollectSmartStartTailAsync(logLines, maxLines, skipLines, ct, contextOverride).ConfigureAwait(false)
            : await CollectAllErrorContextsAsync(logLines, maxLines, skipLines, ct, contextOverride).ConfigureAwait(false);

    /// <summary>--log_failed 模式：找到第一个错误行,输出上下文 + 后续行(跳过纯 Passed 行省 token);无错误时回退 tail</summary>
    private async Task<(List<string> matched, int totalLines)> CollectSmartStartTailAsync(
        IAsyncEnumerable<string> logLines, int maxLines, int skipLines, CancellationToken ct, int? contextOverride = null) {
        var contextBefore = FeatureFlagCatalog.GetInt("GitHubRunLogFilterRunner.ContextBefore");
        var tailFallback = FeatureFlagCatalog.GetInt("GitHubRunLogFilterRunner.TailFallback");
        var effectiveContext = contextOverride ?? contextBefore;
        var matched = new List<string>(maxLines);
        var contextWindow = new Queue<(int LineNumber, string RawLine)>(effectiveContext);
        var tailWindow = new Queue<(int LineNumber, string RawLine)>(tailFallback);
        var skipped = 0;
        var lineNumber = 0;
        var foundError = false;
        var reachedMax = false;

        await foreach (var line in logLines.ConfigureAwait(false)) {
            lineNumber++;
            if (reachedMax) continue;
            if (foundError) {
                if (CiLogAnalyzer.IsPassedTestLine(line.AsSpan())) continue;
                if (skipped < skipLines) { skipped++; continue; }
                matched.Add(FormatLine(lineNumber, line));
                if (matched.Count >= maxLines) reachedMax = true;
            } else if (CiLogAnalyzer.IsErrorIndicator(line.AsSpan())) {
                foundError = true;
                foreach (var (ctxNumber, ctxRaw) in contextWindow) {
                    if (skipped < skipLines) { skipped++; continue; }
                    matched.Add(FormatLine(ctxNumber, ctxRaw));
                    if (matched.Count >= maxLines) { reachedMax = true; break; }
                }
                if (reachedMax) continue;
                if (skipped < skipLines) { skipped++; continue; }
                matched.Add(FormatLine(lineNumber, line));
                if (matched.Count >= maxLines) reachedMax = true;
            } else {
                contextWindow.Enqueue((lineNumber, line));
                if (contextWindow.Count > effectiveContext) contextWindow.Dequeue();
                tailWindow.Enqueue((lineNumber, line));
                if (tailWindow.Count > tailFallback) tailWindow.Dequeue();
            }
        }

        if (!foundError && matched.Count == 0) {
            foreach (var (tailNumber, tailRaw) in tailWindow) {
                if (skipped < skipLines) { skipped++; continue; }
                matched.Add(FormatLine(tailNumber, tailRaw));
                if (matched.Count >= maxLines) break;
            }
        }
        return (matched, lineNumber);
    }

    /// <summary>filter=error 模式：收集所有错误行 + 各自前5后3上下文,跳过无关 Passed 行(错误前置,信息密度高)</summary>
    /// <para>优化G: 上下文去重 — 多个错误行的上下文窗口重叠时,同一行只输出一次(HashSet 按格式化内容去重)</para>
    /// <para>优化H: 错误摘要前置 — 输出开头先显示错误数+类型分布,AI 一眼看到错误规模(委托 CiLogAnalyzer 统一工具类)</para>
    private async Task<(List<string> matched, int totalLines)> CollectAllErrorContextsAsync(
        IAsyncEnumerable<string> logLines, int maxLines, int skipLines, CancellationToken ct, int? contextOverride = null) {
        var state = new ErrorContextState(this, maxLines, skipLines, contextOverride ?? 5, contextOverride ?? 3);
        await foreach (var line in logLines.ConfigureAwait(false)) {
            state.LineNumber++;
            if (state.ReachedMax) continue;
            state.ProcessLine(line);
        }
        return state.BuildResult();
    }

    /// <summary>错误上下文收集状态机 — 封装滑动窗口+去重+分页+max 截断,TryEmit 统一 3 处重复的 skip/dedup/max 守卫</summary>
    /// <summary>单行格式化 — 去时间戳前缀 + 行号前缀,span 直拼避免中间子串分配</summary>
    private string FormatLine(int lineNumber, string rawLine) {
        string? ansiBuffer = null;
        return LineNumberFormatter.Format(lineNumber, GitHubRunLogText.StripLogTimestamp(rawLine.AsSpan(), ref ansiBuffer), _compactLinePrefix);
    }

    private sealed class ErrorContextState {
        private readonly GitHubRunLogFilterRunner _runner;
        private readonly int _maxLines, _skipLines, _contextBefore, _contextAfter;
        private readonly List<string> _matched;
        private readonly HashSet<string> _seen;
        private readonly Queue<(int LineNumber, string RawLine)> _contextWindow;
        private readonly Dictionary<CiErrorCategory, int> _errorCategories;
        private int _skipped, _pendingAfter, _errorCount;

        internal int LineNumber;
        internal bool ReachedMax;

        internal ErrorContextState(GitHubRunLogFilterRunner runner, int maxLines, int skipLines, int contextBefore, int contextAfter) {
            _runner = runner;
            _maxLines = maxLines; _skipLines = skipLines;
            _contextBefore = contextBefore; _contextAfter = contextAfter;
            _matched = new(maxLines);
            _seen = new(StringComparer.Ordinal);
            _contextWindow = new(contextBefore);
            _errorCategories = new();
        }

        private enum EmitOutcome { Skipped, Duplicate, Emitted, ReachedMax }

        /// <summary>统一发射守卫 — skip(分页跳过) → dedup(HashSet 去重) → emit → max(截断)</summary>
        private EmitOutcome TryEmit(string formatted) {
            if (_skipped < _skipLines) { _skipped++; return EmitOutcome.Skipped; }
            if (!_seen.Add(formatted)) return EmitOutcome.Duplicate;
            _matched.Add(formatted);
            if (_matched.Count >= _maxLines) { ReachedMax = true; return EmitOutcome.ReachedMax; }
            return EmitOutcome.Emitted;
        }

        /// <summary>处理单行 — context-after 续 emit / 非错误入滑动窗口 / 错误行 emit 窗口+自身+开启 after（行文本延迟到真正 emit 时才格式化）</summary>
        internal void ProcessLine(string rawLine) {
            if (_pendingAfter > 0) {
                if (TryEmit(_runner.FormatLine(LineNumber, rawLine)) is EmitOutcome.Duplicate or EmitOutcome.Emitted) _pendingAfter--;
                return;
            }
            var line = rawLine.AsSpan();
            if (!CiLogAnalyzer.IsErrorIndicator(line)) {
                _contextWindow.Enqueue((LineNumber, rawLine));
                if (_contextWindow.Count > _contextBefore) _contextWindow.Dequeue();
                return;
            }
            _errorCount++;
            var category = CiLogAnalyzer.ClassifyError(line);
            _errorCategories[category] = _errorCategories.GetValueOrDefault(category) + 1;
            foreach (var (ctxNumber, ctxRaw) in _contextWindow) {
                TryEmit(_runner.FormatLine(ctxNumber, ctxRaw));
                if (ReachedMax) return;
            }
            if (TryEmit(_runner.FormatLine(LineNumber, rawLine)) == EmitOutcome.Emitted) _pendingAfter = _contextAfter;
        }

        /// <summary>构建最终结果 — 有错误时前置摘要行(委托 CiLogAnalyzer.BuildErrorSummary)</summary>
        internal (List<string> matched, int totalLines) BuildResult() {
            if (_errorCount == 0) return (_matched, LineNumber);
            var result = new List<string>(_matched.Count + 1) { CiLogAnalyzer.BuildErrorSummary(_errorCount, _errorCategories) };
            result.AddRange(_matched);
            return (result, LineNumber);
        }
    }
}
