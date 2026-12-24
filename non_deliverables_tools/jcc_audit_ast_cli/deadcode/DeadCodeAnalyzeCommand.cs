namespace JccAuditCli;

/// <summary>
/// deadcode analyze：单编译符号级死代码扫描命令。
/// </summary>
internal static class DeadCodeAnalyzeCommand {
    /// <summary>
    /// 执行 analyze 子命令。
    /// </summary>
    /// <param name="options">选项。</param>
    /// <returns>进程退出码。</returns>
    public static async Task<int> RunAsync(DeadCodeOptions options) {
        var totalSw = Stopwatch.StartNew();
        var projectPaths = await DeadCodeTargetResolver.ResolveProjectPathsAsync(options.Path, options.Scope).ConfigureAwait(false);
        if (projectPaths.Count == 0) {
            Console.Error.WriteLine($"deadcode analyze: 未找到 .csproj（目标: {options.Path}）");
            return DeadCodeExitCodes.UsageError;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var loadSw = Stopwatch.StartNew();
        var compilations = await FastProjectLoader.LoadCompilationsAsync(projectPaths, cts.Token, Console.Error).ConfigureAwait(false);
        loadSw.Stop();

        var graphSw = Stopwatch.StartNew();
        var findings = new List<DeadCodeFinding>();
        var protectedCount = 0;
        foreach (var item in compilations) {
            ReportBindingErrors(item.Compilation, item.Name);
            var analyzer = new DeadCodeSingleCompilationAnalyzer(item.Compilation, item.Name);
            var result = analyzer.Analyze();
            findings.AddRange(result.Findings);
            protectedCount += result.ProtectedCount;
        }
        graphSw.Stop();

        SortFindings(findings);
        totalSw.Stop();
        var deadCount = findings.Count(f => f.Verdict == DeadCodeVerdicts.Dead);
        var report = new DeadCodeReport {
            Mode = "analyze",
            TargetPath = options.Path,
            TotalProjects = compilations.Count,
            Summary = new DeadCodeSummary { Total = findings.Count, Dead = deadCount, Protected = protectedCount },
            TimingsMs = new DeadCodeTimings {
                LoadMs = loadSw.Elapsed.TotalMilliseconds,
                GraphMs = graphSw.Elapsed.TotalMilliseconds,
                TotalMs = totalSw.Elapsed.TotalMilliseconds,
            },
            Findings = findings,
        };
        return await DeadCodeReportWriter.WriteAsync(report, options).ConfigureAwait(false);
    }

    private static void SortFindings(List<DeadCodeFinding> findings) {
        findings.Sort((a, b) => {
            var bySymbol = string.CompareOrdinal(a.Symbol, b.Symbol);
            return bySymbol != 0 ? bySymbol : string.CompareOrdinal(a.Project, b.Project);
        });
    }

    private static void ReportBindingErrors(Compilation compilation, string projectName) {
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count == 0) return;
        Console.Error.WriteLine($"[deadcode] 警告: {projectName} 绑定错误 {errors.Count} 个，可达性结果可能不完整");
        foreach (var error in errors.Take(3)) Console.Error.WriteLine($"  {error}");
    }
}