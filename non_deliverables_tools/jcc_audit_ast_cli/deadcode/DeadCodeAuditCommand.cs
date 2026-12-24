namespace JccAuditCli;

/// <summary>
/// deadcode audit 共享引擎：流式加载项目 → 抽取事实 → 全局建图 → 两域可达性 → 报告。
/// </summary>
internal static class DeadCodeAuditEngine {
    /// <summary>执行审计分析。</summary>
    /// <param name="options">选项。</param>
    /// <returns>审计结果；目标/根清单错误返回 null。</returns>
    public static async Task<DeadCodeAuditResult?> RunAsync(DeadCodeOptions options) {
        var totalSw = Stopwatch.StartNew();
        var projectPaths = await DeadCodeTargetResolver.ResolveProjectPathsAsync(options.Path, options.Scope).ConfigureAwait(false);
        if (projectPaths.Count == 0) {
            Console.Error.WriteLine($"deadcode {options.Command}: 未找到 .csproj（目标: {options.Path}）");
            return null;
        }

        if (!string.IsNullOrWhiteSpace(options.Roots) && !File.Exists(options.Roots)) {
            Console.Error.WriteLine($"deadcode {options.Command}: 根清单不存在: {options.Roots}");
            return null;
        }
        var rootsPath = DeadCodePaths.ResolveRootsPath(options.Roots);
        var roots = rootsPath is null ? new DeadCodeRootsConfig() : DeadCodeRootsConfig.Load(rootsPath);
        if (rootsPath is not null) Console.Error.WriteLine($"[deadcode] 根清单: {rootsPath}");

        var loadSw = Stopwatch.StartNew();
        var facts = await LoadAndExtractAsync(projectPaths, roots, options.Jobs).ConfigureAwait(false);
        loadSw.Stop();

        var useSimd = !options.Simd.Equals("off", StringComparison.OrdinalIgnoreCase);
        var graphSw = Stopwatch.StartNew();
        var graph = DeadCodeGlobalAnalyzer.BuildGraph(facts, options.Jobs, useSimd);
        graphSw.Stop();

        var reachSw = Stopwatch.StartNew();
        var reachability = DeadCodeGlobalAnalyzer.ComputeReachability(graph, useSimd);
        reachSw.Stop();

        var timings = new DeadCodeTimings {
            LoadMs = loadSw.Elapsed.TotalMilliseconds,
            GraphMs = graphSw.Elapsed.TotalMilliseconds,
            ReachabilityMs = reachSw.Elapsed.TotalMilliseconds,
            TotalMs = totalSw.Elapsed.TotalMilliseconds,
        };
        var report = DeadCodeGlobalAnalyzer.BuildReport(graph, reachability, options.Path, facts.Count, timings);
        return new DeadCodeAuditResult { Report = report, Graph = graph, Reachability = reachability };
    }

    private static async Task<List<DeadCodeProjectFacts>> LoadAndExtractAsync(
        IReadOnlyList<string> projectPaths, DeadCodeRootsConfig roots, int jobs) {
        var capacity = Math.Max(2, Math.Min(8, jobs));
        var channel = Channel.CreateBounded<LoadedProjectCompilation>(new BoundedChannelOptions(capacity) {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var loaderTask = FastProjectLoader.LoadCompilationsToChannelAsync(projectPaths, channel.Writer, cts.Token, Console.Error);
        var facts = new List<DeadCodeProjectFacts>();
        var processed = 0;
        await foreach (var loaded in channel.Reader.ReadAllAsync(cts.Token).ConfigureAwait(false)) {
            facts.Add(DeadCodeFactExtractor.Extract(loaded, roots));
            processed++;
            if (processed % 20 == 0) Console.Error.WriteLine($"[deadcode] 事实抽取 {processed} 个项目...");
        }
        await loaderTask.ConfigureAwait(false);
        return facts;
    }
}

/// <summary>deadcode audit 子命令。</summary>
internal static class DeadCodeAuditCommand {
    /// <summary>执行 audit 子命令。</summary>
    /// <param name="options">选项。</param>
    /// <returns>进程退出码。</returns>
    public static async Task<int> RunAsync(DeadCodeOptions options) {
        var result = await DeadCodeAuditEngine.RunAsync(options).ConfigureAwait(false);
        if (result is null) return DeadCodeExitCodes.UsageError;
        return await DeadCodeReportWriter.WriteAsync(result.Report, options).ConfigureAwait(false);
    }
}