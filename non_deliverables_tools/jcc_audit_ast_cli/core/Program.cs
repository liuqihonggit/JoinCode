// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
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

        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal)) {
            PrintUsage();
            return 0;
        }

        // 判断子命令
        if (args[0] == "replace") {
            return await RunReplaceCommand(args[1..]);
        }

        if (args[0] == "audit") {
            // 支持 audit 子命令语法（与默认模式等价）
            return await RunAuditCommand(args[1..]);
        }

        if (args[0] == "ctor-audit") {
            return await RunCtorAuditCommand(args[1..]);
        }

        if (args[0] == "top-files") {
            return await RunTopFilesCommand(args[1..]);
        }

        if (args[0] == "layer-audit") {
            return await RunLayerAuditCommand(args[1..]);
        }

        if (args[0] == "strip-bom") {
            return await RunStripBomCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "fix-async") {
            return await RunFixAsyncCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "fix-async-issues") {
            return await RunFixAsyncIssuesCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "fix-from-build-errors") {
            return await RunFixFromBuildErrorsCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "fix-getawaiter-getresult") {
            return await RunFixGetAwaiterGetResultCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "fix-jcc3016") {
            return await RunFixJcc3016Command(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "analyze-getawaiter") {
            return await RunAnalyzeGetAwaiterCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "fix-disposable-async") {
            return await RunFixDisposableDirectionCommand(args[1..], FixDirection.Async).ConfigureAwait(false);
        }

        if (args[0] == "fix-disposable-sync") {
            return await RunFixDisposableDirectionCommand(args[1..], FixDirection.Sync).ConfigureAwait(false);
        }

        if (args[0] == "fix-jcc9103") {
            return await RunFixJcc9103Command(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "sync-async") {
            return await RunSyncAsyncCommand(args[1..]).ConfigureAwait(false);
        }

        if (args[0] == "cascade-fix") {
            return await RunCascadeFixCommand(args[1..]).ConfigureAwait(false);
        }

        // 默认: 审计模式（直接传 slnx/csproj 路径）
        return await RunAuditCommand(args);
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

        // 确定项目根目录（用于搜索分析器 DLL）
        var projectRoot = FindProjectRoot(targetPath);

        // 加载分析器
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

        // 执行审计
        var engine = new AuditEngine(analyzers);
        AuditReport report;

        var ext = Path.GetExtension(targetPath).ToLowerInvariant();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

        try {
            if (ext == ".slnx" || ext == ".sln") {
                report = await engine.AuditSolutionAsync(targetPath, skipTests, cts.Token, useFastLoader);
            } else if (ext == ".csproj") {
                report = await engine.AuditProjectAsync(targetPath, cts.Token);
            } else {
                Console.Error.WriteLine($"不支持的文件类型: {ext}。请提供 .csproj 或 .slnx 文件。");
                return 1;
            }
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("审计超时（10 分钟限制）。");
            return 2;
        }

        // 过滤结果（如果指定了 --filter）
        if (!string.IsNullOrEmpty(filter)) {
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
            report = report with {
                Projects = filteredProjects,
                TotalDiagnostics = filteredProjects.Sum(p => p.TotalDiagnostics),
            };
        }

        // 输出结果
        var json = JsonSerializer.Serialize(report, AuditReportContext.Default.AuditReport);

        // 默认日志：未指定 --output 时自动生成 audit-report-{时间戳}.json
        var outputWasDefaulted = string.IsNullOrEmpty(outputPath);
        if (outputWasDefaulted) {
            var ts = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            outputPath = $"audit-report-{ts}.json";
        }
        var fullOutputPath = Path.GetFullPath(outputPath);
        await SafeFileIO.WriteAllTextAsync(outputPath, json);
        Console.WriteLine($"[日志路径] 报告已写入: {fullOutputPath}{(outputWasDefaulted ? " (自动生成)" : "")}");
        Console.WriteLine($"[日志路径] AI 可读取此文件获取完整诊断报告");

        if (format == "text") {
            PrintTextReport(report);
        }

        // 返回退出码：有 Warning 则返回 3，有 Error 则返回 4，无诊断返回 0
        if (report.TotalDiagnostics == 0) {
            Console.WriteLine("未发现 JCC 诊断，代码质量良好。");
            return 0;
        }

        var hasError = report.Projects.Any(p => p.Diagnostics.Any(d => d.Severity == "Error"));
        var hasWarning = report.Projects.Any(p => p.Diagnostics.Any(d => d.Severity == "Warning"));
        return hasError ? 4 : hasWarning ? 3 : 0;
    }
}
