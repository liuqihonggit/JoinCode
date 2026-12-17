namespace JccAuditCli;

public sealed partial class AuditEngine {
    /// <summary>
    /// 审计单个项目
    /// </summary>
    public async Task<AuditReport> AuditProjectAsync(string projectPath, CancellationToken ct = default) {
        var msbuildProps = CreateMsBuildProps();

        using var workspace = MSBuildWorkspace.Create(msbuildProps);
        workspace.SkipUnrecognizedProjects = true;

        var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: ct);
        var result = await AuditProjectCoreAsync(project, ct);

        return new AuditReport {
            TargetPath = projectPath,
            Timestamp = DateTime.UtcNow,
            TotalProjects = 1,
            TotalDiagnostics = result.TotalDiagnostics,
            Projects = [result],
        };
    }

    /// <summary>
    /// 层依赖审计：检测七层架构违规引用（反向依赖、循环依赖）
    /// 返回 LayerAuditReport，用于独立 layer-audit 子命令
    /// </summary>
    public async Task<LayerAuditReport> AuditLayersAsync(
        string solutionPath, bool skipTests = false, CancellationToken ct = default) {
        Console.WriteLine($"正在加载解决方案（层依赖审计）: {solutionPath}");

        var msbuildProps = CreateMsBuildProps();
        using var workspace = MSBuildWorkspace.Create(msbuildProps);
        workspace.SkipUnrecognizedProjects = true;
        workspace.LoadMetadataForReferencedProjects = false;

        var projectPaths = await SlnxParser.ParseProjectPaths(solutionPath).ConfigureAwait(false);
        var filteredPaths = projectPaths
            .Where(p => !skipTests || !IsTestProjectPath(p))
            .ToList();

        var projects = new List<Project>();
        var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var projectPath in filteredPaths) {
            if (ct.IsCancellationRequested) break;
            var fullPath = Path.GetFullPath(projectPath);
            if (loadedPaths.Contains(fullPath)) continue;

            try {
                var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: ct);
                projects.Add(project);
                foreach (var p in workspace.CurrentSolution.Projects) {
                    if (p.FilePath is not null)
                        loadedPaths.Add(Path.GetFullPath(p.FilePath));
                }
            } catch (Exception ex) {
                Console.Error.WriteLine($"  加载项目失败: {Path.GetFileName(projectPath)} - {ex.Message}");
            }
        }

        Console.WriteLine($"  项目加载完成 ({projects.Count}/{filteredPaths.Count})");

        var violations = LayerDependencyAuditor.Audit(projects);
        var errorCount = violations.Count(v => v.Severity == "Error");

        Console.WriteLine($"  发现 {violations.Count} 个层依赖违规（{errorCount} Error）");

        return new LayerAuditReport {
            TargetPath = solutionPath,
            TotalProjects = projects.Count,
            TotalViolations = violations.Count,
            ErrorCount = errorCount,
            Violations = violations,
        };
    }

    /// <summary>
    /// 构造函数参数审计：扫描解决方案中所有胖构造函数（参数 > 阈值）
    /// 返回 ConstructorParamReport，用于独立 ctor-audit 子命令
    /// </summary>
    public async Task<ConstructorParamReport> AuditConstructorsAsync(
        string solutionPath, int threshold = ConstructorParamCounter.DefaultThreshold,
        bool skipTests = false, CancellationToken ct = default) {
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        Console.WriteLine($"正在加载解决方案（构造函数审计）: {solutionPath}");
        using var workspace = MSBuildWorkspace.Create(CreateMsBuildProps());
        workspace.SkipUnrecognizedProjects = true;
        workspace.LoadMetadataForReferencedProjects = false;
        var projects = await LoadCtorAuditProjectsAsync(workspace, solutionPath, skipTests, ct).ConfigureAwait(false);
        Console.WriteLine($"  项目加载完成 ({projects.Count} 个)");
        var allFatCtors = await ExtractFatConstructorsAsync(projects, threshold, ct).ConfigureAwait(false);
        totalSw.Stop();
        Console.WriteLine($"构造函数审计完成，耗时: {totalSw.Elapsed.TotalSeconds:F1}s");
        return new ConstructorParamReport {
            TargetPath = solutionPath, Timestamp = DateTime.UtcNow, Threshold = threshold,
            TotalFatCtors = allFatCtors.Count,
            Constructors = allFatCtors.OrderByDescending(c => c.ParameterCount).ToList(),
        };
    }

    private async Task<List<Project>> LoadCtorAuditProjectsAsync(
        MSBuildWorkspace workspace, string solutionPath, bool skipTests, CancellationToken ct) {
        var ext = Path.GetExtension(solutionPath).ToLowerInvariant();
        if (ext == ".csproj") return [await workspace.OpenProjectAsync(solutionPath, cancellationToken: ct).ConfigureAwait(false)];
        if (ext != ".slnx" && ext != ".sln")
            throw new ArgumentException($"[GEN064] 不支持的文件类型: {ext}。请提供 .csproj 或 .slnx 文件。");
        var projectPaths = await SlnxParser.ParseProjectPaths(solutionPath).ConfigureAwait(false);
        var filteredPaths = projectPaths
            .Where(p => !p.Contains("Generator", StringComparison.Ordinal))
            .Where(p => !skipTests || !IsTestProjectPath(p)).ToList();
        Console.WriteLine($"  包含 {filteredPaths.Count} 个项目");
        var projects = new List<Project>();
        var loadedPaths = new HashSet<string>(workspace.CurrentSolution.Projects.Where(p => p.FilePath is not null)
            .Select(p => Path.GetFullPath(p.FilePath ?? string.Empty)), StringComparer.OrdinalIgnoreCase);
        foreach (var projectPath in filteredPaths) {
            if (ct.IsCancellationRequested) break;
            var fullPath = Path.GetFullPath(projectPath);
            if (loadedPaths.Contains(fullPath)) {
                AddLoadedProjectIfExists(workspace, fullPath, projects);
                continue;
            }
            try {
                var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: ct).ConfigureAwait(false);
                projects.Add(project);
                foreach (var p in workspace.CurrentSolution.Projects) {
                    if (p.FilePath is not null) loadedPaths.Add(Path.GetFullPath(p.FilePath));
                }
            } catch (Exception ex) {
                Console.Error.WriteLine($"  加载项目失败: {Path.GetFileName(projectPath)} - {ex.Message}");
            }
        }
        return projects;
    }

    private async Task<List<ConstructorParamInfo>> ExtractFatConstructorsAsync(
        List<Project> projects, int threshold, CancellationToken ct) {
        var completed = 0;
        var extractResults = new ConcurrentBag<IEnumerable<ConstructorParamInfo>>();
        await BoundedWorkQueue.RunAsync(projects, MaxConcurrency, async (project, token) => {
            try {
                using var projectCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                projectCts.CancelAfter(TimeSpan.FromSeconds(120));
                var compilation = await project.GetCompilationAsync(projectCts.Token).ConfigureAwait(false);
                if (compilation is null) {
                    Console.Error.WriteLine($"  编译失败: {project.Name}");
                    return;
                }
                var fatCtors = ConstructorParamCounter.Extract(compilation, threshold);
                var count = Interlocked.Increment(ref completed);
                Console.WriteLine($"  [{count}/{projects.Count}] {project.Name} - {fatCtors.Count} 个胖构造函数");
                extractResults.Add(fatCtors);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                var count = Interlocked.Increment(ref completed);
                Console.Error.WriteLine($"  [{count}/{projects.Count}] 项目超时: {project.Name}");
            } catch (Exception ex) {
                var count = Interlocked.Increment(ref completed);
                Console.Error.WriteLine($"  [{count}/{projects.Count}] 项目失败: {project.Name} - {ex.Message}");
            }
        }, ct).ConfigureAwait(false);
        return extractResults.SelectMany(r => r).ToList();
    }

    /// <summary>
    /// 从已加载的工作区中查找并复用匹配的项目（按文件路径全路径比较）。
    /// 若找到匹配项目则加入结果列表，否则跳过。
    /// </summary>
    private static void AddLoadedProjectIfExists(MSBuildWorkspace workspace, string fullPath, List<Project> projects) {
        var existing = workspace.CurrentSolution.Projects
            .FirstOrDefault(p => p.FilePath is not null &&
                string.Equals(Path.GetFullPath(p.FilePath), fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            projects.Add(existing);
    }

    /// <summary>
    /// 并行处理项目列表：编译 + 分析
    /// </summary>
    private async Task<List<ProjectAuditResult>> ProcessProjectsParallelAsync(
        IReadOnlyList<Project> projects, CancellationToken ct) {
        var results = new ProjectAuditResult[projects.Count];
        var completed = 0;

        await BoundedWorkQueue.RunAsync(
            Enumerable.Range(0, projects.Count).ToList(),
            MaxConcurrency,
            async (index, token) => {
                var project = projects[index];
                try {
                    using var projectCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    projectCts.CancelAfter(TimeSpan.FromSeconds(120));

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var result = await AuditProjectCoreAsync(project, projectCts.Token);
                    sw.Stop();

                    var count = Interlocked.Increment(ref completed);
                    Console.WriteLine($"  [{count}/{projects.Count}] {project.Name} - {result.TotalDiagnostics} 条诊断 ({sw.Elapsed.TotalSeconds:F1}s)");

                    results[index] = result;
                } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                    var count = Interlocked.Increment(ref completed);
                    Console.Error.WriteLine($"  [{count}/{projects.Count}] 项目超时: {project.Name}");
                    results[index] = new ProjectAuditResult {
                        ProjectName = project.Name,
                        ProjectPath = project.FilePath ?? string.Empty,
                    };
                } catch (Exception ex) {
                    var count = Interlocked.Increment(ref completed);
                    Console.Error.WriteLine($"  [{count}/{projects.Count}] 项目失败: {project.Name} - {ex.Message}");
                    results[index] = new ProjectAuditResult {
                        ProjectName = project.Name,
                        ProjectPath = project.FilePath ?? string.Empty,
                    };
                }
            },
            ct).ConfigureAwait(false);
        return results.Where(r => r is not null).ToList();
    }

    /// <summary>
    /// 审计单个 Roslyn Project 对象（核心逻辑）
    /// </summary>
    private async Task<ProjectAuditResult> AuditProjectCoreAsync(Project project, CancellationToken ct) {
        // 获取编译结果
        var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
        if (compilation is null) {
            Console.Error.WriteLine($"  编译失败: {project.Name}");
            return new ProjectAuditResult {
                ProjectName = project.Name,
                ProjectPath = project.FilePath ?? string.Empty,
            };
        }

        // 调试：输出语法树数量
        Console.WriteLine($"  [{project.Name}] 语法树数量: {compilation.SyntaxTrees.Count()}");

        // 清除 NoWarn 对 JCC 规则的抑制，确保审计能检测到所有违规
        var specificOptions = compilation.Options.SpecificDiagnosticOptions;
        var modifiedOptions = new Dictionary<string, ReportDiagnostic>(specificOptions);
        foreach (var kvp in specificOptions) {
            if (kvp.Key.StartsWith("JCC", StringComparison.Ordinal) &&
                kvp.Value == ReportDiagnostic.Suppress) {
                modifiedOptions[kvp.Key] = ReportDiagnostic.Warn;
            }
        }
        var newOptions = compilation.Options.WithSpecificDiagnosticOptions(
            modifiedOptions.ToImmutableHamT());
        compilation = compilation.WithOptions(newOptions);

        // 添加分析器并获取诊断
        var compilationWithAnalyzers = compilation.WithAnalyzers(_analyzers.ToImmutableArray());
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
            ProjectName = project.Name,
            ProjectPath = project.FilePath ?? string.Empty,
            TotalDiagnostics = auditDiagnostics.Count,
            WarningCount = auditDiagnostics.Count(d => d.Severity == "Warning"),
            ErrorCount = auditDiagnostics.Count(d => d.Severity == "Error"),
            InfoCount = auditDiagnostics.Count(d => d.Severity == "Info" || d.Severity == "Hidden"),
            Diagnostics = auditDiagnostics,
        };
    }

    /// <summary>
    /// 创建 MSBuild 属性字典：跳过不必要的构建步骤
    /// </summary>
    private static Dictionary<string, string> CreateMsBuildProps() {
        return new Dictionary<string, string> {
            ["BuildProjectReferences"] = "false",
            ["SkipResolvePackageAssets"] = "true",
        };
    }

    /// <summary>
    /// 判断项目名称是否为测试项目
    /// </summary>
    private static bool IsTestProject(string projectName) {
        return projectName.Contains("Test", StringComparison.Ordinal) ||
               projectName.Contains("Benchmark", StringComparison.Ordinal) ||
               projectName.Contains("MockServer", StringComparison.Ordinal) ||
               projectName.Contains("E2E", StringComparison.Ordinal);
    }

    /// <summary>
    /// 判断项目路径是否为测试项目
    /// </summary>
    private static bool IsTestProjectPath(string projectPath) {
        var fileName = Path.GetFileNameWithoutExtension(projectPath);
        return IsTestProject(fileName) ||
               projectPath.Contains("\\tests\\", StringComparison.Ordinal) ||
               projectPath.Contains("/tests/", StringComparison.Ordinal);
    }

    /// <summary>
    /// 检测所有项目的 DI 循环依赖
    /// </summary>
    private async Task<List<DiCycleInfo>> DetectDiCyclesAsync(
        IReadOnlyList<Project> projects, CancellationToken ct) {
        var allRegistrations = new List<ServiceRegistration>();
        var allDependencies = new List<ConstructorDependency>();

        // 从每个项目中提取 DI 注册和构造函数依赖
        var extractTasks = projects.Select(async project => {
            using var projectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            projectCts.CancelAfter(TimeSpan.FromSeconds(120));

            var compilation = await project.GetCompilationAsync(projectCts.Token).ConfigureAwait(false);
            if (compilation is null)
                return new DiRegistrationExtraction([], []);

            return DiRegistrationExtractor.Extract(compilation);
        });

        var extractResults = await Task.WhenAll(extractTasks).ConfigureAwait(false);
        foreach (var (regs, deps) in extractResults) {
            allRegistrations.AddRange(regs);
            allDependencies.AddRange(deps);
        }

        // 构建服务到实现的映射
        var serviceToImpl = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var reg in allRegistrations) {
            if (reg.ServiceType != reg.ImplementationType)
                serviceToImpl[reg.ServiceType] = reg.ImplementationType;
        }

        // 检测循环
        var cycles = DiCycleDetector.DetectCycles(allRegistrations, allDependencies, serviceToImpl);
        return cycles;
    }

    /// <summary>
    /// 将 DI 循环结果转换为 ProjectAuditResult
    /// </summary>
    private static ProjectAuditResult[] BuildCycleAuditResults(List<DiCycleInfo> cycles) {
        if (cycles.Count == 0)
            return [];

        var diagnostics = new List<AuditDiagnostic>(cycles.Count);
        foreach (var cycle in cycles) {
            var cyclePath = string.Join(" → ", cycle.Path);
            var message = $"DI 循环依赖: {cyclePath}。服务在构造时相互依赖，会导致 StackOverflowException。";

            // 为循环的每条边创建诊断
            foreach (var edge in cycle.Edges) {
                diagnostics.Add(new AuditDiagnostic {
                    RuleId = "JCC9001",
                    Severity = "Error",
                    Message = message,
                    FilePath = edge.File ?? string.Empty,
                    Line = edge.Line ?? 0,
                    Column = 1,
                    Category = "DiCycle",
                });
            }
        }

        return [new ProjectAuditResult
        {
            ProjectName = "DI Cycles",
            ProjectPath = string.Empty,
            TotalDiagnostics = diagnostics.Count,
            ErrorCount = diagnostics.Count,
            WarningCount = 0,
            InfoCount = 0,
            Diagnostics = diagnostics,
        }];
    }

    /// <summary>
    /// 检测所有项目的胖构造函数（参数数量超过阈值）
    /// </summary>
    private async Task<List<ConstructorParamInfo>> DetectFatConstructorsAsync(
        IReadOnlyList<Project> projects, CancellationToken ct) {
        var allFatCtors = new List<ConstructorParamInfo>();

        var extractTasks = projects.Select(async project => {
            using var projectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            projectCts.CancelAfter(TimeSpan.FromSeconds(120));

            var compilation = await project.GetCompilationAsync(projectCts.Token).ConfigureAwait(false);
            if (compilation is null)
                return Enumerable.Empty<ConstructorParamInfo>();

            return ConstructorParamCounter.Extract(compilation);
        });

        var extractResults = await Task.WhenAll(extractTasks).ConfigureAwait(false);
        foreach (var ctors in extractResults) {
            allFatCtors.AddRange(ctors);
        }

        return allFatCtors;
    }

    /// <summary>
    /// 将胖构造函数结果转换为 ProjectAuditResult
    /// </summary>
    private static ProjectAuditResult[] BuildFatCtorAuditResults(List<ConstructorParamInfo> fatCtors) {
        if (fatCtors.Count == 0)
            return [];

        var diagnostics = new List<AuditDiagnostic>(fatCtors.Count);
        foreach (var ctor in fatCtors) {
            var paramList = string.Join(", ", ctor.ParameterTypes);
            var message = $"胖构造函数: {ctor.ClassName} 有 {ctor.ParameterCount} 个参数（{paramList}）。" +
                         $"建议重构为中间件模式，将相关参数聚合为中间件上下文，减少构造函数注入。";

            diagnostics.Add(new AuditDiagnostic {
                RuleId = "JCC9003",
                Severity = ctor.ParameterCount >= 12 ? "Error" : "Warning",
                Message = message,
                FilePath = ctor.FilePath,
                Line = ctor.LineNumber,
                Column = 1,
                Category = "FatConstructor",
            });
        }

        var errorCount = diagnostics.Count(d => d.Severity == "Error");
        var warningCount = diagnostics.Count(d => d.Severity == "Warning");

        return [new ProjectAuditResult
        {
            ProjectName = "Fat Constructors",
            ProjectPath = string.Empty,
            TotalDiagnostics = diagnostics.Count,
            ErrorCount = errorCount,
            WarningCount = warningCount,
            InfoCount = 0,
            Diagnostics = diagnostics,
        }];
    }

    private async Task<List<DisposableConsistencyInfo>> DetectDisposableConsistencyAsync(
        IReadOnlyList<Project> projects, CancellationToken ct) {
        var allIssues = new List<DisposableConsistencyInfo>();

        var extractTasks = projects.Select(async project => {
            using var projectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            projectCts.CancelAfter(TimeSpan.FromSeconds(120));

            var compilation = await project.GetCompilationAsync(projectCts.Token).ConfigureAwait(false);
            if (compilation is null)
                return Enumerable.Empty<DisposableConsistencyInfo>();

            return DisposableConsistencyChecker.Extract(compilation);
        });

        var extractResults = await Task.WhenAll(extractTasks).ConfigureAwait(false);
        foreach (var issues in extractResults) {
            allIssues.AddRange(issues);
        }

        return allIssues;
    }

    private static ProjectAuditResult[] BuildDisposableAuditResults(List<DisposableConsistencyInfo> issues) {
        if (issues.Count == 0)
            return [];

        var diagnostics = new List<AuditDiagnostic>(issues.Count);
        foreach (var issue in issues) {
            diagnostics.Add(new AuditDiagnostic {
                RuleId = issue.RuleId,
                Severity = issue.Severity,
                Message = issue.Message,
                FilePath = issue.FilePath,
                Line = issue.Line,
                Column = 1,
                Category = "DisposableConsistency",
            });
        }

        var errorCount = diagnostics.Count(d => d.Severity == "Error");
        var warningCount = diagnostics.Count(d => d.Severity == "Warning");

        return [new ProjectAuditResult
        {
            ProjectName = "Disposable Consistency",
            ProjectPath = string.Empty,
            TotalDiagnostics = diagnostics.Count,
            ErrorCount = errorCount,
            WarningCount = warningCount,
            InfoCount = 0,
            Diagnostics = diagnostics,
        }];
    }
}
