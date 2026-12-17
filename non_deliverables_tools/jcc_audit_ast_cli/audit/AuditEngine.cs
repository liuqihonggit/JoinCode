namespace JccAuditCli;

/// <summary>
/// 项目审计引擎：编译项目并收集诊断
/// </summary>
public sealed partial class AuditEngine {
    private readonly List<DiagnosticAnalyzer> _analyzers;
    private static readonly int MaxConcurrency = Math.Min(Environment.ProcessorCount, 16);

    /// <summary>构造审计引擎。</summary>
    /// <param name="analyzers">诊断分析器列表。</param>
    public AuditEngine(List<DiagnosticAnalyzer> analyzers) {
        _analyzers = analyzers;
    }

    /// <summary>
    /// 审计解决方案中的所有项目
    /// 支持 .sln（MSBuildWorkspace 原生）和 .slnx（手动解析后逐个加载）
    /// </summary>
    /// <param name="useFastLoader">使用快速加载器（ProjectCollection 并行 + 预编译 DLL 引用），跳过 MSBuildWorkspace</param>
    public async Task<AuditReport> AuditSolutionAsync(string solutionPath, bool skipTests = false, CancellationToken ct = default, bool useFastLoader = false) {
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        Console.WriteLine($"正在加载解决方案: {solutionPath}{(useFastLoader ? " (快速模式)" : "")}");

        var ext = Path.GetExtension(solutionPath).ToLowerInvariant();

        if (ext == ".slnx") {
            return useFastLoader
                ? await AuditSlnxFastAsync(solutionPath, skipTests, ct)
                : await AuditSlnxAsync(solutionPath, skipTests, ct);
        }

        // .sln 格式：使用 MSBuildWorkspace 原生加载
        var msbuildProps = CreateMsBuildProps();

        using var workspace = MSBuildWorkspace.Create(msbuildProps);
        workspace.SkipUnrecognizedProjects = true;
        workspace.LoadMetadataForReferencedProjects = false;

        var solution = await workspace.OpenSolutionAsync(solutionPath, cancellationToken: ct);

        if (workspace.Diagnostics.Count > 0) {
            foreach (var diag in workspace.Diagnostics.Where(d => d.Kind == WorkspaceDiagnosticKind.Failure)) {
                Console.Error.WriteLine($"  工作区警告: {diag.Message}");
            }
        }

        // 过滤并并行处理项目
        var projects = solution.Projects
            .Where(p => !p.Name.Contains("Generator", StringComparison.Ordinal))
            .Where(p => !skipTests || !IsTestProject(p.Name))
            .ToList();

        var projectResults = await ProcessProjectsParallelAsync(projects, ct);

        totalSw.Stop();
        Console.WriteLine($"审计完成，耗时: {totalSw.Elapsed.TotalSeconds:F1}s");

        return new AuditReport {
            TargetPath = solutionPath,
            Timestamp = DateTime.UtcNow,
            TotalProjects = projectResults.Count,
            TotalDiagnostics = projectResults.Sum(r => r.TotalDiagnostics),
            Projects = projectResults,
        };
    }

    /// <summary>
    /// 快速审计 .slnx：用 ProjectCollection 并行加载 + 预编译 DLL 引用 + 直接 CSharpCompilation
    /// 跳过 MSBuildWorkspace 开销
    /// </summary>
    private async Task<AuditReport> AuditSlnxFastAsync(string slnxPath, bool skipTests, CancellationToken ct) {
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        var projectPaths = await SlnxParser.ParseProjectPaths(slnxPath).ConfigureAwait(false);
        Console.WriteLine($"  .slnx 包含 {projectPaths.Count} 个项目");

        var filteredPaths = projectPaths
            .Where(p => !p.Contains("Generator", StringComparison.Ordinal))
            .Where(p => !skipTests || !IsTestProjectPath(p))
            .ToList();

        // 流水线：用 Channel 连接编译创建 → 分析，重叠执行
        var channel = System.Threading.Channels.Channel.CreateBounded<LoadedProjectCompilation>(
            new System.Threading.Channels.BoundedChannelOptions(MaxConcurrency) { SingleReader = false, SingleWriter = false });

        // 启动编译创建生产者（后台并行加载 + 创建 Compilation，完成后写入 Channel）
        var loadTask = Task.Run(async () => {
            await FastProjectLoader.LoadCompilationsToChannelAsync(filteredPaths, channel.Writer, ct).ConfigureAwait(false);
        }, ct);

        // 并行消费：分析 + Disposable 检测同时进行
        var analyzeSw = System.Diagnostics.Stopwatch.StartNew();
        var projectResults = new ConcurrentBag<ProjectAuditResult>();
        var disposableIssues = new ConcurrentBag<DisposableConsistencyInfo>();
        var processedCount = 0;

        var consumerTasks = Enumerable.Range(0, MaxConcurrency).Select(async _ => {
            await foreach (var item in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) {
                try {
                    using var projectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    projectCts.CancelAfter(TimeSpan.FromSeconds(120));

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var result = await AnalyzeCompilationAsync(item.Name, item.FilePath, item.Compilation, projectCts.Token);
                    sw.Stop();

                    var issues = DisposableConsistencyChecker.Extract(item.Compilation);
                    foreach (var issue in issues)
                        disposableIssues.Add(issue);

                    var count = Interlocked.Increment(ref processedCount);
                    Console.WriteLine($"  [{count}/{filteredPaths.Count}] {item.Name} - {result.TotalDiagnostics} 条诊断 ({sw.Elapsed.TotalSeconds:F1}s)");
                    projectResults.Add(result);
                } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                    var count = Interlocked.Increment(ref processedCount);
                    Console.Error.WriteLine($"  [{count}/{filteredPaths.Count}] 项目超时: {item.Name}");
                    projectResults.Add(new ProjectAuditResult { ProjectName = item.Name, ProjectPath = item.FilePath });
                } catch (Exception ex) {
                    var count = Interlocked.Increment(ref processedCount);
                    Console.Error.WriteLine($"  [{count}/{filteredPaths.Count}] 项目失败: {item.Name} - {ex.Message}");
                    projectResults.Add(new ProjectAuditResult { ProjectName = item.Name, ProjectPath = item.FilePath });
                }
            }
        }).ToList(); // ToList 立即启动所有消费者任务

        await loadTask.ConfigureAwait(false);
        await Task.WhenAll(consumerTasks).ConfigureAwait(false);
        analyzeSw.Stop();
        return BuildFastAuditReport(slnxPath, projectResults, disposableIssues, analyzeSw, totalSw);
    }

    private AuditReport BuildFastAuditReport(
        string slnxPath,
        ConcurrentBag<ProjectAuditResult> projectResults,
        ConcurrentBag<DisposableConsistencyInfo> disposableIssues,
        System.Diagnostics.Stopwatch analyzeSw,
        System.Diagnostics.Stopwatch totalSw) {
        Console.WriteLine($"  [统计] 分析+Disposable 检测完成，耗时: {analyzeSw.Elapsed.TotalSeconds:F1}s");

        var disposableIssueList = disposableIssues.ToList();
        if (disposableIssueList.Count > 0) {
            var jcc9102 = disposableIssueList.Count(d => d.RuleId == "JCC9102");
            var jcc9103 = disposableIssueList.Count(d => d.RuleId == "JCC9103");
            Console.WriteLine($"  [统计] Disposable 一致性问题: {disposableIssueList.Count} 处 (JCC9102={jcc9102}, JCC9103={jcc9103})");
        }

        var disposableResults = BuildDisposableAuditResults(disposableIssueList);
        var results = projectResults.ToList();
        results.AddRange(disposableResults);
        totalSw.Stop();
        Console.WriteLine($"[统计] 快速审计完成，耗时: {totalSw.Elapsed.TotalSeconds:F1}s");

        return new AuditReport {
            TargetPath = slnxPath,
            Timestamp = DateTime.UtcNow,
            TotalProjects = results.Count,
            TotalDiagnostics = results.Sum(r => r.TotalDiagnostics),
            Projects = results,
        };
    }

    /// <summary>
    /// 分析单个 CSharpCompilation（核心逻辑，与 AuditProjectCoreAsync 类似但直接用 Compilation）
    /// </summary>
    private async Task<ProjectAuditResult> AnalyzeCompilationAsync(string name, string filePath, CSharpCompilation compilation, CancellationToken ct) {
        // 清除 NoWarn 对 JCC 规则的抑制（仅当存在被抑制的 JCC 规则时才创建新 Compilation）
        var specificOptions = compilation.Options.SpecificDiagnosticOptions;
        var hasSuppressedJcc = specificOptions.Any(kvp =>
            kvp.Key.StartsWith("JCC", StringComparison.Ordinal) && kvp.Value == ReportDiagnostic.Suppress);
        if (hasSuppressedJcc) {
            var modifiedOptions = new Dictionary<string, ReportDiagnostic>(specificOptions);
            foreach (var kvp in specificOptions) {
                if (kvp.Key.StartsWith("JCC", StringComparison.Ordinal) && kvp.Value == ReportDiagnostic.Suppress) {
                    modifiedOptions[kvp.Key] = ReportDiagnostic.Warn;
                }
            }
            compilation = compilation.WithOptions(compilation.Options.WithSpecificDiagnosticOptions(
                modifiedOptions.ToImmutableHamT()));
        }

        // 添加分析器并获取诊断（启用并发分析）
        var analyzerOptions = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: null,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false);
        var compilationWithAnalyzers = compilation.WithAnalyzers(
            _analyzers.ToImmutableArray(),
            analyzerOptions);
        var allDiagnostics = await compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync(ct).ConfigureAwait(false);
        var diagnostics = allDiagnostics
            .Where(d => d.Id.StartsWith("JCC", StringComparison.Ordinal))
            .ToList();

        var auditDiagnostics = diagnostics.Select(d => {
            var lineSpan = d.Location.GetLineSpan();
            return new AuditDiagnostic {
                RuleId = d.Id,
                Severity = d.Severity.ToString(),
                Message = d.GetMessage(),
                FilePath = lineSpan.Path,
                Line = lineSpan.StartLinePosition.Line + 1,
                Column = lineSpan.StartLinePosition.Character + 1,
                Category = d.Descriptor.Category,
            };
        }).ToList();

        return new ProjectAuditResult {
            ProjectName = name,
            ProjectPath = filePath,
            TotalDiagnostics = auditDiagnostics.Count,
            WarningCount = auditDiagnostics.Count(d => d.Severity == "Warning"),
            ErrorCount = auditDiagnostics.Count(d => d.Severity == "Error"),
            InfoCount = auditDiagnostics.Count(d => d.Severity == "Info" || d.Severity == "Hidden"),
            Diagnostics = auditDiagnostics,
        };
    }

    /// <summary>
    /// 审计 .slnx 解决方案：解析项目列表后逐个加载
    /// 使用单个 MSBuildWorkspace 避免重复初始化
    /// </summary>
    private async Task<AuditReport> AuditSlnxAsync(string slnxPath, bool skipTests, CancellationToken ct) {
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        var projectPaths = await SlnxParser.ParseProjectPaths(slnxPath).ConfigureAwait(false);
        Console.WriteLine($"  .slnx 包含 {projectPaths.Count} 个项目");

        // 过滤掉 Generator 项目和测试项目
        var filteredPaths = projectPaths
            .Where(p => !p.Contains("Generator", StringComparison.Ordinal))
            .Where(p => !skipTests || !IsTestProjectPath(p))
            .ToList();

        // 创建单个 workspace，所有项目共享
        var msbuildProps = CreateMsBuildProps();
        using var workspace = MSBuildWorkspace.Create(msbuildProps);
        workspace.SkipUnrecognizedProjects = true;
        workspace.LoadMetadataForReferencedProjects = false;

        // 阶段1：加载所有项目到 workspace（串行，MSBuildWorkspace 非线程安全）
        // MSBuildWorkspace 会自动加载依赖项目，需跳过已加载的
        var projects = new List<Project>();
        var loadSw = System.Diagnostics.Stopwatch.StartNew();
        var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 先收集当前 workspace 已有的项目（理论上为空，但防御性编程）
        foreach (var p in workspace.CurrentSolution.Projects) {
            if (p.FilePath is not null)
                loadedPaths.Add(p.FilePath);
        }

        foreach (var projectPath in filteredPaths) {
            if (ct.IsCancellationRequested) break;

            // 跳过已加载的项目（可能作为依赖被自动加载）
            var fullPath = Path.GetFullPath(projectPath);
            if (loadedPaths.Contains(fullPath)) {
                // 从 workspace 中获取已加载的项目
                var existing = workspace.CurrentSolution.Projects
                    .FirstOrDefault(p => p.FilePath is not null &&
                        string.Equals(Path.GetFullPath(p.FilePath), fullPath, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                    projects.Add(existing);
                continue;
            }

            try {
                var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: ct);
                projects.Add(project);

                // 记录此次加载引入的所有新项目（依赖项）
                foreach (var p in workspace.CurrentSolution.Projects) {
                    if (p.FilePath is not null)
                        loadedPaths.Add(Path.GetFullPath(p.FilePath));
                }
            } catch (Exception ex) {
                Console.Error.WriteLine($"  加载项目失败: {Path.GetFileName(projectPath)} - {ex.Message}");
            }
        }
        loadSw.Stop();
        Console.WriteLine($"  [统计] 项目加载完成 ({projects.Count}/{filteredPaths.Count})，耗时: {loadSw.Elapsed.TotalSeconds:F1}s");

        // 阶段2：并行编译+分析
        var projectResults = await ProcessProjectsParallelAsync(projects, ct);

        // 阶段3：DI 循环依赖检测（跨项目）
        var cycles = await DetectDiCyclesAsync(projects, ct);
        if (cycles.Count > 0) {
            Console.WriteLine($"  发现 {cycles.Count} 个 DI 循环依赖:");
            foreach (var cycle in cycles) {
                Console.WriteLine($"    循环: {string.Join(" → ", cycle.Path)}");
            }
        }

        // 将循环结果作为虚拟 "DI Cycles" 项目结果前置
        var cycleResults = BuildCycleAuditResults(cycles);
        projectResults = [.. cycleResults, .. projectResults];

        // 阶段4：胖构造函数检测（参数 > 阈值，建议中间件模式重构）
        var fatCtors = await DetectFatConstructorsAsync(projects, ct);
        if (fatCtors.Count > 0) {
            Console.WriteLine($"  发现 {fatCtors.Count} 个胖构造函数（参数 > {ConstructorParamCounter.DefaultThreshold}）:");
            foreach (var fc in fatCtors.OrderByDescending(c => c.ParameterCount).Take(10)) {
                Console.WriteLine($"    [{fc.ParameterCount}] {fc.ClassName} - {fc.ConstructorSignature}");
            }
        }

        var fatCtorResults = BuildFatCtorAuditResults(fatCtors);
        projectResults = [.. fatCtorResults, .. projectResults];

        // 阶段5：IDisposable/IAsyncDisposable 一致性检测
        var disposableIssues = await DetectDisposableConsistencyAsync(projects, ct);
        if (disposableIssues.Count > 0) {
            Console.WriteLine($"  发现 {disposableIssues.Count} 个 IDisposable 一致性问题:");
            foreach (var di in disposableIssues) {
                Console.WriteLine($"    [{di.RuleId}] {di.TypeName}: {di.Message}");
            }
        }

        var disposableResults = BuildDisposableAuditResults(disposableIssues);
        projectResults = [.. disposableResults, .. projectResults];

        totalSw.Stop();
        Console.WriteLine($"审计完成，耗时: {totalSw.Elapsed.TotalSeconds:F1}s");

        return new AuditReport {
            TargetPath = slnxPath,
            Timestamp = DateTime.UtcNow,
            TotalProjects = projectResults.Count,
            TotalDiagnostics = projectResults.Sum(r => r.TotalDiagnostics),
            Projects = projectResults,
        };
    }
}
