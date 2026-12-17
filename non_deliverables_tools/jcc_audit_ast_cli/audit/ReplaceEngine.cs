namespace JccAuditCli;

/// <summary>
/// AST 批量替换引擎：加载 CodeFixProvider 并应用修复到磁盘文件
/// </summary>
public sealed class ReplaceEngine {
    private readonly List<DiagnosticAnalyzer> _analyzers;
    private readonly List<CodeFixProvider> _codeFixProviders;

    /// <summary>
    /// 构造替换引擎。
    /// </summary>
    /// <param name="analyzers">诊断分析器列表。</param>
    /// <param name="codeFixProviders">代码修复提供者列表。</param>
    public ReplaceEngine(List<DiagnosticAnalyzer> analyzers, List<CodeFixProvider> codeFixProviders) {
        _analyzers = analyzers;
        _codeFixProviders = codeFixProviders;
    }

    /// <summary>
    /// 对解决方案应用指定规则的 CodeFix
    /// 支持 .sln（MSBuildWorkspace 原生）和 .slnx（手动解析后逐个加载）
    /// </summary>
    public async Task<ReplaceResult> ReplaceSolutionAsync(
        string solutionPath, string ruleId, bool fixAll, bool dryRun, CancellationToken ct) {
        Console.WriteLine($"正在加载解决方案: {solutionPath}");

        var ext = Path.GetExtension(solutionPath).ToLowerInvariant();

        // .slnx 格式：手动解析项目列表，逐个加载
        if (ext == ".slnx") {
            return await ReplaceSlnxAsync(solutionPath, ruleId, fixAll, dryRun, ct);
        }

        // .sln 格式：使用 MSBuildWorkspace 原生加载
        var msbuildProps = new Dictionary<string, string> {
            ["BuildProjectReferences"] = "false",
            ["SkipResolvePackageAssets"] = "true",
        };

        using var workspace = MSBuildWorkspace.Create(msbuildProps);
        workspace.SkipUnrecognizedProjects = true;
        workspace.LoadMetadataForReferencedProjects = false;

        var solution = await workspace.OpenSolutionAsync(solutionPath, cancellationToken: ct);
        var result = new ReplaceResult();

        foreach (var project in solution.Projects) {
            if (project.Name.Contains("Generator", StringComparison.Ordinal))
                continue;

            var (modifiedSolution, projectResult) = await ReplaceProjectAsync(
                project, ruleId, fixAll, dryRun, ct);

            result.ProjectResults.Add(projectResult);
            result.ModifiedSolution = modifiedSolution;
        }

        // 应用更改到磁盘
        if (!dryRun && result.HasChanges) {
            var success = workspace.TryApplyChanges(result.ModifiedSolution ?? throw new InvalidOperationException("ModifiedSolution is null despite HasChanges being true."));
            if (!success) {
                Console.Error.WriteLine("工作区应用更改失败。");
                result.ApplySuccess = false;
            } else {
                result.ApplySuccess = true;
                Console.WriteLine($"已将 {result.TotalFixesApplied} 处修复写入磁盘。");
            }
        }

        return result;
    }

    /// <summary>
    /// 对 .slnx 解决方案应用 CodeFix：解析项目列表后逐个加载
    /// </summary>
    private async Task<ReplaceResult> ReplaceSlnxAsync(
        string slnxPath, string ruleId, bool fixAll, bool dryRun, CancellationToken ct) {
        var projectPaths = await SlnxParser.ParseProjectPaths(slnxPath).ConfigureAwait(false);
        Console.WriteLine($"  .slnx 包含 {projectPaths.Count} 个项目");

        var result = new ReplaceResult();

        foreach (var projectPath in projectPaths) {
            if (ct.IsCancellationRequested) break;

            // 跳过 Generator 项目
            if (projectPath.Contains("Generator", StringComparison.Ordinal)) {
                Console.WriteLine($"  跳过 Generator 项目: {Path.GetFileName(projectPath)}");
                continue;
            }

            try {
                var projectResult = await ReplaceProjectAsync(projectPath, ruleId, fixAll, dryRun, ct);
                result.ProjectResults.AddRange(projectResult.ProjectResults);
                if (projectResult.ApplySuccess == true)
                    result.ApplySuccess = true;
            } catch (Exception ex) {
                Console.Error.WriteLine($"  加载项目失败: {projectPath} - {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// 对单个项目应用指定规则的 CodeFix
    /// </summary>
    public async Task<ReplaceResult> ReplaceProjectAsync(
        string projectPath, string ruleId, bool fixAll, bool dryRun, CancellationToken ct) {
        Console.WriteLine($"正在加载项目: {projectPath}");

        var msbuildProps = new Dictionary<string, string> {
            ["BuildProjectReferences"] = "false",
        };

        using var workspace = MSBuildWorkspace.Create(msbuildProps);
        workspace.SkipUnrecognizedProjects = true;

        var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: ct);
        var (modifiedSolution, projectResult) = await ReplaceProjectAsync(
            project, ruleId, fixAll, dryRun, ct);

        var result = new ReplaceResult {
            ModifiedSolution = modifiedSolution,
        };
        result.ProjectResults.Add(projectResult);

        if (!dryRun && result.HasChanges) {
            var success = workspace.TryApplyChanges(result.ModifiedSolution ?? throw new InvalidOperationException("ModifiedSolution is null despite HasChanges being true."));
            result.ApplySuccess = success;
        }

        return result;
    }

    /// <summary>
    /// 对单个 Roslyn Project 应用 CodeFix
    /// </summary>
    private async Task<(Solution? ModifiedSolution, ProjectReplaceResult Result)> ReplaceProjectAsync(
        Project project, string ruleId, bool fixAll, bool dryRun, CancellationToken ct) {
        var result = new ProjectReplaceResult { ProjectName = project.Name, ProjectPath = project.FilePath ?? string.Empty };
        Console.WriteLine($"  编译项目: {project.Name}");
        var compilation = await project.GetCompilationAsync(ct);
        if (compilation is null) {
            Console.Error.WriteLine($"  编译失败: {project.Name}");
            return (null, result);
        }
        var compilationWithAnalyzers = compilation.WithAnalyzers(_analyzers.ToImmutableArray());
        var targetDiagnostics = (await compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync(ct)).Where(d => d.Id == ruleId).ToList();
        if (targetDiagnostics.Count == 0) {
            Console.WriteLine($"  项目 {project.Name}: 无 {ruleId} 诊断，跳过。");
            return (project.Solution, result);
        }
        Console.WriteLine($"  项目 {project.Name}: 发现 {targetDiagnostics.Count} 条 {ruleId} 诊断");
        var matchingProviders = _codeFixProviders.Where(p => p.FixableDiagnosticIds.Contains(ruleId)).ToList();
        if (matchingProviders.Count == 0) {
            Console.WriteLine($"  项目 {project.Name}: 无匹配的 CodeFixProvider (规则: {ruleId})");
            Console.WriteLine($"  可用的 CodeFixProvider 规则: {string.Join(", ", _codeFixProviders.SelectMany(p => p.FixableDiagnosticIds).Distinct())}");
            result.DiagnosticsFound = targetDiagnostics.Count;
            return (project.Solution, result);
        }
        var (currentSolution, totalFixes) = await ApplyFixLoopAsync(
            project, matchingProviders, ruleId, fixAll, dryRun, targetDiagnostics.Count, result, ct).ConfigureAwait(false);
        result.DiagnosticsFound = targetDiagnostics.Count;
        result.FixesApplied = totalFixes;
        return (currentSolution, result);
    }

    private async Task<(Solution Solution, int TotalFixes)> ApplyFixLoopAsync(
        Project project, List<Microsoft.CodeAnalysis.CodeFixes.CodeFixProvider> matchingProviders,
        string ruleId, bool fixAll, bool dryRun, int targetCount, ProjectReplaceResult result, CancellationToken ct) {
        var currentSolution = project.Solution;
        var totalFixes = 0;
        var maxIterations = fixAll ? targetCount * 2 : 1;
        for (var iteration = 0; iteration < maxIterations; iteration++) {
            var currentProject = currentSolution.GetProject(project.Id);
            if (currentProject is null) break;
            var currentCompilation = await currentProject.GetCompilationAsync(ct);
            if (currentCompilation is null) break;
            var currentDiagnostics = await currentCompilation.WithAnalyzers(_analyzers.ToImmutableArray()).GetAnalyzerDiagnosticsAsync(ct);
            var remainingDiagnostics = currentDiagnostics.Where(d => d.Id == ruleId).ToList();
            if (remainingDiagnostics.Count == 0) break;
            var diagnostic = remainingDiagnostics[0];
            var wasFixed = false;
            foreach (var provider in matchingProviders) {
                var fixedSolution = await TryApplyCodeFix(currentProject, provider, diagnostic, dryRun, ct);
                if (fixedSolution is null) continue;
                currentSolution = fixedSolution;
                totalFixes++;
                wasFixed = true;
                if (dryRun) RecordDryRunChanges(currentSolution, project.Solution, result);
                else {
                    var lineSpan = diagnostic.Location.GetLineSpan();
                    Console.WriteLine($"    已修复: {lineSpan.Path}:{lineSpan.StartLinePosition.Line + 1}");
                }
                break;
            }
            if (!wasFixed) {
                Console.WriteLine($"    无法修复诊断: {diagnostic.Location.GetLineSpan().Path}:{diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1}");
                break;
            }
            if (!fixAll) break;
        }
        return (currentSolution, totalFixes);
    }

    private static void RecordDryRunChanges(Solution currentSolution, Solution originalSolution, ProjectReplaceResult result) {
        var changes = currentSolution.GetChanges(originalSolution);
        foreach (var projectChange in changes.GetProjectChanges()) {
            foreach (var docId in projectChange.GetChangedDocuments()) {
                var doc = currentSolution.GetDocument(docId);
                if (doc?.FilePath is null) continue;
                result.ModifiedFiles.Add(doc.FilePath);
                Console.WriteLine($"    [DryRun] 将修改: {doc.FilePath}");
            }
        }
    }

    /// <summary>
    /// 尝试对单个诊断应用 CodeFix
    /// </summary>
    private static async Task<Solution?> TryApplyCodeFix(
        Project project, CodeFixProvider provider, Diagnostic diagnostic, bool dryRun, CancellationToken ct) {
        // 找到诊断所在的文档
        var tree = diagnostic.Location.SourceTree;
        if (tree is null) return null;

        var document = project.Documents.FirstOrDefault(d => d.FilePath == tree.FilePath);
        if (document is null) return null;

        // 收集 CodeAction
        var codeActions = new List<CodeAction>();

        var codeFixContext = new CodeFixContext(
            document,
            diagnostic,
            (action, _) => codeActions.Add(action),
            ct);

        try {
            await provider.RegisterCodeFixesAsync(codeFixContext);
        } catch (Exception ex) {
            Console.Error.WriteLine($"    RegisterCodeFixes 失败: {ex.Message}");
            return null;
        }

        if (codeActions.Count == 0) return null;

        // 应用第一个 CodeAction
        var codeAction = codeActions[0];
        var operations = await codeAction.GetOperationsAsync(ct);
        var applyOperation = operations.OfType<ApplyChangesOperation>().FirstOrDefault();

        if (applyOperation is null) return null;

        if (dryRun) {
            // DryRun: 返回修改后的 Solution 但不实际应用
            return applyOperation.ChangedSolution;
        }

        return applyOperation.ChangedSolution;
    }
}

/// <summary>
/// 替换结果
/// </summary>
public sealed class ReplaceResult {
    /// <summary>获取项目替换结果列表。</summary>
    public List<ProjectReplaceResult> ProjectResults { get; init; } = [];
    /// <summary>获取或设置修改后的解决方案。</summary>
    public Solution? ModifiedSolution { get; set; }
    /// <summary>获取或设置是否应用成功。</summary>
    public bool? ApplySuccess { get; set; }
    /// <summary>获取是否有变更。</summary>
    public bool HasChanges => ProjectResults.Any(r => r.FixesApplied > 0 || r.ModifiedFiles.Count > 0);
    /// <summary>获取已应用修复总数。</summary>
    public int TotalFixesApplied => ProjectResults.Sum(r => r.FixesApplied);
}

/// <summary>
/// 项目替换结果
/// </summary>
public sealed class ProjectReplaceResult {
    /// <summary>获取项目名称。</summary>
    public string ProjectName { get; init; } = string.Empty;
    /// <summary>获取项目路径。</summary>
    public string ProjectPath { get; init; } = string.Empty;
    /// <summary>获取或设置发现的诊断数。</summary>
    public int DiagnosticsFound { get; set; }
    /// <summary>获取或设置已应用修复数。</summary>
    public int FixesApplied { get; set; }
    /// <summary>获取已修改文件列表。</summary>
    public List<string> ModifiedFiles { get; init; } = [];
}