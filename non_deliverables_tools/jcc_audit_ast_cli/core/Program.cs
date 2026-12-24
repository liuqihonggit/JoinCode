namespace JccAuditCli;

/// <summary>
/// jcc-audit CLI 入口
/// 用法:
///   审计: jcc-audit &lt;csproj-or-slnx-path&gt; [--analyzer-dir &lt;dir&gt;] [--output &lt;file&gt;] [--format json|text]
///   替换: jcc-audit replace &lt;csproj-or-slnx-path&gt; --rule &lt;JCC规则ID&gt; [--fix-all] [--dry-run]
/// </summary>
public static partial class Program {
    /// <summary>
    /// 程序入口。
    /// </summary>
    /// <param name="args">命令行参数。</param>
    public static async Task<int> Main(string[] args) {
        // 注册 MSBuild，确保 MSBuildWorkspace 能找到正确的构建工具
        Microsoft.Build.Locator.MSBuildLocator.RegisterDefaults();

        if (args.Length == 0) {
            PrintUsage();
            return 0;
        }

        if (args[0] == "deadcode") {
            return await DeadCodeCli.RunAsync(args[1..]).ConfigureAwait(false);
        }

        if (args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal)) {
            PrintUsage();
            return 0;
        }

        return await DispatchCommandAsync(args);
    }

    private static async Task<int> DispatchCommandAsync(string[] args) {
        var rest = args[1..];
        return args[0] switch {
            "replace" => await RunReplaceCommand(rest).ConfigureAwait(false),
            "audit" => await RunAuditCommand(rest).ConfigureAwait(false),
            "ctor-audit" => await RunCtorAuditCommand(rest).ConfigureAwait(false),
            "top-files" => await RunTopFilesCommand(rest).ConfigureAwait(false),
            "layer-audit" => await RunLayerAuditCommand(rest).ConfigureAwait(false),
            "strip-bom" => await RunStripBomCommand(rest).ConfigureAwait(false),
            "fix-async" => await RunFixAsyncCommand(rest).ConfigureAwait(false),
            "fix-async-issues" => await RunFixAsyncIssuesCommand(rest).ConfigureAwait(false),
            "fix-from-build-errors" => await RunFixFromBuildErrorsCommand(rest).ConfigureAwait(false),
            "fix-getawaiter-getresult" => await RunFixGetAwaiterGetResultCommand(rest).ConfigureAwait(false),
            "fix-jcc3016" => await RunFixJcc3016Command(rest).ConfigureAwait(false),
            "analyze-getawaiter" => await RunAnalyzeGetAwaiterCommand(rest).ConfigureAwait(false),
            "fix-disposable-async" => await RunFixDisposableDirectionCommand(rest, FixDirection.Async).ConfigureAwait(false),
            "fix-disposable-sync" => await RunFixDisposableDirectionCommand(rest, FixDirection.Sync).ConfigureAwait(false),
            "fix-jcc9103" => await RunFixJcc9103Command(rest).ConfigureAwait(false),
            "sync-async" => await RunSyncAsyncCommand(rest).ConfigureAwait(false),
            "cascade-fix" => await RunCascadeFixCommand(rest).ConfigureAwait(false),
            _ => await RunAuditCommand(args).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// 审计模式：扫描诊断并输出报告
    /// </summary>
    private static async Task<int> RunAuditCommand(string[] args) {
        var targetPath = args[0];
        var analyzerDir = GetArgValue(args, "--analyzer-dir") ?? string.Empty;
        var outputPath = GetArgValue(args, "--output") ?? string.Empty;
        var format = GetArgValue(args, "--format") ?? "json";
        var filter = GetArgValue(args, "--filter") ?? string.Empty;
        var skipTests = args.Contains("--skip-tests", StringComparer.Ordinal);
        var useFastLoader = args.Contains("--fast", StringComparer.Ordinal);
        var projectRoot = FindProjectRoot(targetPath);
        Console.WriteLine("=== JccAuditCli ===");
        Console.WriteLine($"目标: {targetPath}");
        Console.WriteLine($"项目根: {projectRoot}");
        if (string.IsNullOrEmpty(analyzerDir)) {
            analyzerDir = AnalyzerLoader.FindAnalyzerDirectory(projectRoot);
            if (string.IsNullOrEmpty(analyzerDir)) {
                Console.Error.WriteLine("未找到分析器 DLL。请先用 build.ps1 构建项目，或用 --analyzer-dir 指定路径。");
                return 1;
            }
        }
        Console.WriteLine($"分析器目录: {analyzerDir}");
        var analyzers = AnalyzerLoader.LoadAnalyzers(analyzerDir, filter);
        if (analyzers.Count == 0) {
            Console.Error.WriteLine("未加载到任何分析器。");
            return 1;
        }
        Console.WriteLine($"已加载 {analyzers.Count} 个分析器");

        var (report, auditError) = await ExecuteAuditAsync(new AuditEngine(analyzers), targetPath, skipTests, useFastLoader);
        if (report is null) return auditError ?? 1;
        if (!string.IsNullOrEmpty(filter)) report = FilterAuditReport(report, filter);
        await WriteAuditReportAsync(report, format, outputPath);
        return ComputeAuditExitCode(report);
    }

    private static async Task<(AuditReport? Report, int? Error)> ExecuteAuditAsync(
        AuditEngine engine, string targetPath, bool skipTests, bool useFastLoader) {
        var ext = Path.GetExtension(targetPath).ToLowerInvariant();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try {
            if (ext == ".slnx" || ext == ".sln") return (await engine.AuditSolutionAsync(targetPath, skipTests, cts.Token, useFastLoader), null);
            if (ext == ".csproj") return (await engine.AuditProjectAsync(targetPath, cts.Token), null);
            Console.Error.WriteLine($"不支持的文件类型: {ext}。请提供 .csproj 或 .slnx 文件。");
            return (null, 1);
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("审计超时（10 分钟限制）。");
            return (null, 2);
        }
    }

    private static AuditReport FilterAuditReport(AuditReport report, string filter) {
        var filteredProjects = new List<ProjectAuditResult>();
        foreach (var project in report.Projects) {
            var filteredDiags = project.Diagnostics.Where(d => d.RuleId == filter).ToList();
            filteredProjects.Add(project with {
                Diagnostics = filteredDiags,
                TotalDiagnostics = filteredDiags.Count,
                WarningCount = filteredDiags.Count(d => d.Severity == "Warning"),
                ErrorCount = filteredDiags.Count(d => d.Severity == "Error"),
                InfoCount = filteredDiags.Count(d => d.Severity == "Info" || d.Severity == "Hidden"),
            });
        }
        return report with { Projects = filteredProjects, TotalDiagnostics = filteredProjects.Sum(p => p.TotalDiagnostics) };
    }

    private static async Task WriteAuditReportAsync(AuditReport report, string format, string outputPath) {
        var json = JsonSerializer.Serialize(report, AuditReportContext.Default.AuditReport);
        var outputWasDefaulted = string.IsNullOrEmpty(outputPath);
        if (outputWasDefaulted) outputPath = $"audit-report-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        var fullOutputPath = Path.GetFullPath(outputPath);
        await SafeFileIO.WriteAllTextAsync(outputPath, json);
        Console.WriteLine($"[日志路径] 报告已写入: {fullOutputPath}{(outputWasDefaulted ? " (自动生成)" : "")}");
        Console.WriteLine($"[日志路径] AI 可读取此文件获取完整诊断报告");
        if (format == "text") PrintTextReport(report);
    }

    private static int ComputeAuditExitCode(AuditReport report) {
        if (report.TotalDiagnostics == 0) {
            Console.WriteLine("未发现 JCC 诊断，代码质量良好。");
            return 0;
        }
        var hasError = report.Projects.Any(p => p.Diagnostics.Any(d => d.Severity == "Error"));
        var hasWarning = report.Projects.Any(p => p.Diagnostics.Any(d => d.Severity == "Warning"));
        return hasError ? 4 : hasWarning ? 3 : 0;
    }

}
