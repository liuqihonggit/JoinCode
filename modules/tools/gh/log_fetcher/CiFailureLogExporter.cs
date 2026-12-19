/// <summary>CI 失败日志落盘请求（DSG066 P8）。</summary>
internal sealed record CiFailureLogExportRequest(
    string Owner, string Repo, string RunId, string? WorkingDir,
    IReadOnlyList<long>? FailedJobIds = null, IReadOnlyList<RunJobItemResponse>? KnownJobs = null);

/// <summary>单个失败 job 的落盘结果。</summary>
internal sealed record CiFailureLogFile(
    long JobId, string JobName, string Path, long Bytes, int Lines, bool Truncated, string? Error);

/// <summary>一次 CI 失败日志落盘的汇总（DSG066 P8）。</summary>
internal sealed record CiFailureLogBundle(string Directory, IReadOnlyList<CiFailureLogFile> Files, TimeSpan Elapsed, int SkippedJobs) {
    /// <summary>面向 AI 的固定段：列出每个文件的绝对路径 + 一句「直接读文件」的下一步。</summary>
    public string FormatSection() {
        var okCount = Files.Count(file => file.Error is null);
        var sb = new StringBuilder();
        sb.AppendLine($"📁 失败日志已并行落盘（{okCount}/{Files.Count} 个 job，耗时 {Elapsed.TotalSeconds:F1}s）{(SkippedJobs > 0 ? $"，另有 {SkippedJobs} 个超出上限未下载" : string.Empty)}：");
        foreach (var file in Files) {
            if (file.Error is not null) {
                sb.AppendLine($"- [job {file.JobId}] {file.JobName}：拉取失败（{file.Error}）");
                continue;
            }
            var size = file.Bytes >= 1024 * 1024
                ? $"{file.Bytes / 1024.0 / 1024.0:F1}MB"
                : $"{Math.Max(1, file.Bytes / 1024)}KB";
            var truncated = file.Truncated ? "，已截断" : string.Empty;
            sb.AppendLine($"- [job {file.JobId}] {file.JobName}：{file.Path}（{size}，{file.Lines} 行{truncated}）");
        }
        sb.Append("👉 直接用 FileRead 读取上述文件定位失败原因；日志已完整下载（除非标注截断），无需再执行 gh run view --log。");
        return sb.ToString();
    }
}

/// <summary>
/// CI 失败日志并行落盘（DSG066 P8）— gh_run_wait / gh_run_watch / gh_pr_wait 发现失败后默认把失败 job 的完整日志
/// 并行写到 <c>&lt;workingDir&gt;/.jcc/ci-logs/run-&lt;runId&gt;/&lt;jobId&gt;-&lt;安全job名&gt;.log</c>，并提示 AI 直接读取。
/// <para>约束：单个 job 失败只标注不抛错（不把等待成功结果翻成错误）；并发 / 数量 / 单文件字节数均有上限；取消向上传播。</para>
/// </summary>
internal static class CiFailureLogExporter {
    private const string DirectoryName = ".jcc";
    private const string SubDirectory = "ci-logs";

    /// <summary>
    /// 尝试落盘——开关关闭 / 无日志运行器 / 无失败 job 时返回 null（调用方无感跳过）。
    /// </summary>
    /// <param name="runner">日志过滤运行器（命中 LSM 缓存不重复下载）。</param>
    /// <param name="fs">文件系统抽象（测试用 InMemoryFileSystem）。</param>
    /// <param name="request">落盘请求（目标 run、工作目录、失败 job 线索）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<CiFailureLogBundle?> TryExportAsync(
        GitHubRunLogFilterRunner? runner, IFileSystem fs, CiFailureLogExportRequest request, CancellationToken ct) {
        if (runner is null || !JccFeatureFlags.GhCiFailureLogsEnabled) return null;
        var failedJobs = await ResolveFailedJobsAsync(runner, request, ct).ConfigureAwait(false);
        if (failedJobs.Count == 0) return null;

        var maxJobs = Math.Max(1, FeatureFlagCatalog.GetInt("GhCiFailureLogs.MaxJobs"));
        var selected = failedJobs.Take(maxJobs).ToArray();
        var skipped = Math.Max(0, failedJobs.Count - maxJobs);
        var root = ResolveRootDirectory(fs, request);
        fs.CreateDirectory(root);

        var started = Stopwatch.GetTimestamp();
        var files = await ExportAllAsync(runner, fs, request, root, selected, ct).ConfigureAwait(false);
        return new CiFailureLogBundle(root, files, Stopwatch.GetElapsedTime(started), skipped);
    }

    private static async Task<List<(long Id, string Name)>> ResolveFailedJobsAsync(
        GitHubRunLogFilterRunner runner, CiFailureLogExportRequest request, CancellationToken ct) {
        if (request.KnownJobs is { Count: > 0 } known)
            return MatchFailedJobs(known, request.FailedJobIds);
        var (jobs, _) = await runner.TryGetOrFetchJobsAsync(request.Owner, request.Repo, request.RunId, false, ct).ConfigureAwait(false);
        return MatchFailedJobs(jobs, request.FailedJobIds);
    }

    private static List<(long Id, string Name)> MatchFailedJobs(
        IReadOnlyList<RunJobItemResponse> jobs, IReadOnlyList<long>? ids) {
        var result = new List<(long Id, string Name)>();
        var idList = ids is { Count: > 0 } list ? list : null;
        foreach (var job in jobs) {
            var id = job.Id.Value;
            if (id <= 0) continue;
            if (idList is not null && !idList.Contains(id)) continue;
            if (idList is null && !CiJobSeverityExtensions.FromConclusion(job.Conclusion ?? string.Empty).IsAnomaly()) continue;
            result.Add((id, string.IsNullOrWhiteSpace(job.Name) ? $"job-{id}" : job.Name));
        }
        if (idList is null) return result;
        foreach (var id in idList) {
            if (result.All(item => item.Id != id)) result.Add((id, $"job-{id}"));
        }
        return result;
    }

    private static string ResolveRootDirectory(IFileSystem fs, CiFailureLogExportRequest request) {
        var baseDir = string.IsNullOrWhiteSpace(request.WorkingDir) ? Directory.GetCurrentDirectory() : request.WorkingDir;
        return fs.GetFullPath(Path.Combine(baseDir, DirectoryName, SubDirectory, $"run-{request.RunId}"));
    }

    private static async Task<IReadOnlyList<CiFailureLogFile>> ExportAllAsync(
        GitHubRunLogFilterRunner runner, IFileSystem fs, CiFailureLogExportRequest request,
        string root, IReadOnlyList<(long Id, string Name)> jobs, CancellationToken ct) {
        var concurrency = Math.Max(1, FeatureFlagCatalog.GetInt("GhCiFailureLogs.MaxConcurrency"));
        var results = new CiFailureLogFile?[jobs.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, jobs.Count),
            new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
            async (index, token) => {
                results[index] = await ExportOneAsync(runner, fs, request, root, jobs[index], token).ConfigureAwait(false);
            }).ConfigureAwait(false);
        return results.OfType<CiFailureLogFile>().ToArray();
    }

    private static async Task<CiFailureLogFile> ExportOneAsync(
        GitHubRunLogFilterRunner runner, IFileSystem fs, CiFailureLogExportRequest request,
        string root, (long Id, string Name) job, CancellationToken ct) {
        try {
            var maxBytes = Math.Max(1024, FeatureFlagCatalog.GetInt("GhCiFailureLogs.MaxBytesPerJob"));
            var (content, bytes, lines, truncated) = await ReadJobLogAsync(runner, request, job.Id, maxBytes, ct).ConfigureAwait(false);
            var path = Path.Combine(root, BuildFileName(job.Id, job.Name));
            await fs.WriteAllTextAsync(path, content, ct).ConfigureAwait(false);
            return new CiFailureLogFile(job.Id, job.Name, path, bytes, lines, truncated, null);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return new CiFailureLogFile(job.Id, job.Name, string.Empty, 0, 0, false, ex.Message);
        }
    }

    private static async Task<(string Content, long Bytes, int Lines, bool Truncated)> ReadJobLogAsync(
        GitHubRunLogFilterRunner runner, CiFailureLogExportRequest request, long jobId, int maxBytes, CancellationToken ct) {
        var sb = new StringBuilder();
        long bytes = 0;
        var lines = 0;
        var truncated = false;
        await foreach (var line in runner.GetOrFetchJobLogsAsync(request.Owner, request.Repo, request.RunId, jobId, false, ct).ConfigureAwait(false)) {
            var lineBytes = Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes + lineBytes > maxBytes) {
                truncated = true;
                sb.AppendLine($"... (已截断：单文件上限 {maxBytes} 字节，完整日志用 gh run view {request.RunId} --log 查看)");
                break;
            }
            sb.AppendLine(line);
            bytes += lineBytes;
            lines++;
        }
        if (lines == 0 && !truncated) sb.AppendLine("(该 job 无日志输出)");
        return (sb.ToString(), bytes, lines, truncated);
    }

    private static string BuildFileName(long jobId, string jobName) {
        var sb = new StringBuilder();
        foreach (var ch in jobName) {
            if (sb.Length >= 40) break;
            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_');
        }
        var safe = sb.Length == 0 ? "job" : sb.ToString();
        return $"{jobId}-{safe}.log";
    }
}