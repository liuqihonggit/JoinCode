
namespace McpToolDispatch;

/// <summary>
/// 代码索引工具处理器 - 提供 C# AST 符号搜索、定义/引用查找、调用图与依赖图分析等功能
/// </summary>
[McpToolDispatch(ToolCategory.CodeIndex, Optional = true)]
public sealed partial class CodeIndexToolHandlers {
    private readonly ICodeIndexer _indexer;
    private readonly IProgressiveDisclosure? _disclosure;

    /// <summary>
    /// 初始化 <see cref="CodeIndexToolHandlers"/> 实例
    /// </summary>
    /// <param name="indexer">代码索引器</param>
    /// <param name="disclosure">渐进式披露器（可选）</param>
    public CodeIndexToolHandlers(ICodeIndexer indexer, IProgressiveDisclosure? disclosure = null) {
        _indexer = indexer ?? throw new ArgumentNullException(nameof(indexer));
        _disclosure = disclosure;
    }

















    /// <summary>
    /// 查找指定项目的项目依赖
    /// </summary>
    /// <param name="project_path">项目文件路径（.csproj）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含项目依赖列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetProjectDeps, "Find project dependencies of a specified project", "code_index")]
    public async Task<ToolResult> GetProjectDependenciesAsync(
        [McpToolParameter("Project file path (.csproj)")] string project_path,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(project_path)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ProjectPathCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var deps = await _indexer.ProjectDependencyGraph.GetProjectDependenciesAsync(project_path, cancellationToken).ConfigureAwait(false);

            if (deps.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.ProjectNoDependencies, project_path)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.ProjectDependenciesOf, project_path, deps.Count));
            sb.AppendLine();

            for (var i = 0; i < deps.Count; i++) {
                sb.AppendLine($"{i + 1}. {deps[i].TargetProjectPath}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindProjectDependenciesFailed, ex.Message)).Build();
        }
    }

    /// <summary>
    /// 查找依赖于指定项目的所有项目
    /// </summary>
    /// <param name="project_path">项目文件路径（.csproj）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含项目被依赖列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetProjectDependents, "Find projects that depend on a specified project", "code_index")]
    public async Task<ToolResult> GetProjectDependentsAsync(
        [McpToolParameter("Project file path (.csproj)")] string project_path,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(project_path)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ProjectPathCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var dependents = await _indexer.ProjectDependencyGraph.GetProjectDependentsAsync(project_path, cancellationToken).ConfigureAwait(false);

            if (dependents.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoProjectDependsOn, project_path)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.ProjectDependentsOf, project_path, dependents.Count));
            sb.AppendLine();

            for (var i = 0; i < dependents.Count; i++) {
                sb.AppendLine($"{i + 1}. {dependents[i].SourceProjectPath}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindProjectDependentsFailed, ex.Message)).Build();
        }
    }


    /// <summary>
    /// 查找指定项目引用的 NuGet 包
    /// </summary>
    /// <param name="project_path">项目文件路径（.csproj）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含 NuGet 包列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetProjectNuGets, "Find NuGet packages referenced by a specified project", "code_index")]
    public async Task<ToolResult> GetProjectNuGetPackagesAsync(
        [McpToolParameter("Project file path (.csproj)")] string project_path,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(project_path)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ProjectPathCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var packages = await _indexer.ProjectDependencyGraph.GetProjectNuGetPackagesAsync(project_path, cancellationToken).ConfigureAwait(false);

            if (packages.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.ProjectNoNuGetPackages, project_path)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.ProjectNuGetPackages, project_path, packages.Count));
            sb.AppendLine();

            for (var i = 0; i < packages.Count; i++) {
                var pkg = packages[i];
                sb.AppendLine($"{i + 1}. {pkg.PackageName}{(pkg.Version is not null ? $" ({pkg.Version})" : "")}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindNuGetPackagesFailed, ex.Message)).Build();
        }
    }

    /// <summary>
    /// 查找引用指定 NuGet 包的所有项目
    /// </summary>
    /// <param name="package_name">NuGet 包名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含项目列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetNuGetProjects, "Find all projects referencing a specified NuGet package", "code_index")]
    public async Task<ToolResult> GetProjectsUsingNuGetPackageAsync(
        [McpToolParameter("NuGet package name")] string package_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(package_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.PackageNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var projects = await _indexer.ProjectDependencyGraph.GetProjectsUsingNuGetPackageAsync(package_name, cancellationToken).ConfigureAwait(false);

            if (projects.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoProjectUsingNuGet, package_name)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.ProjectsUsingNuGet, package_name, projects.Count));
            sb.AppendLine();

            for (var i = 0; i < projects.Count; i++) {
                sb.AppendLine($"{i + 1}. {projects[i]}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindProjectsFailed, ex.Message)).Build();
        }
    }

    /// <summary>
    /// 列出工作区中的所有项目
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含所有项目列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetAllProjects, "List all projects in the workspace", "code_index")]
    public async Task<ToolResult> GetAllProjectsAsync(
        CancellationToken cancellationToken = default) {
        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var projects = await _indexer.ProjectDependencyGraph.GetAllProjectsAsync(cancellationToken).ConfigureAwait(false);

            if (projects.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoIndexedProjects)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.WorkspaceProjects, projects.Count));
            sb.AppendLine();

            for (var i = 0; i < projects.Count; i++) {
                var project = projects[i];
                sb.AppendLine($"{i + 1}. {project.Name}");
                sb.AppendLine($"   {L.T(StringKey.LabelPath, project.FilePath)}");

                if (!string.IsNullOrEmpty(project.TargetFramework)) {
                    sb.AppendLine($"   {L.T(StringKey.LabelTargetFramework, project.TargetFramework)}");
                }

                if (!string.IsNullOrEmpty(project.OutputType)) {
                    sb.AppendLine($"   {L.T(StringKey.LabelOutputType, project.OutputType)}");
                }

                sb.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ListProjectsFailed, ex.Message)).Build();
        }
    }

    private static string FormatSymbolKind(SymbolKind kind) {
        return kind switch {
            SymbolKind.Class => ObjectSymbol.DiamondFilled.ToValue(),
            SymbolKind.Struct => ObjectSymbol.Struct.ToValue(),
            SymbolKind.Interface => ObjectSymbol.ArrowRight.ToValue(),
            SymbolKind.Enum => ObjectSymbol.List.ToValue(),
            SymbolKind.Method => ObjectSymbol.Directory.ToValue(),
            SymbolKind.Property => StatusSymbol.Stop.ToValue(),
            SymbolKind.Field => ObjectSymbol.DiamondFilled.ToValue(),
            SymbolKind.Event => ObjectSymbol.Lightning.ToValue(),
            SymbolKind.Delegate => ObjectSymbol.Directory.ToValue(),
            SymbolKind.Namespace => ObjectSymbol.Directory.ToValue(),
            SymbolKind.Constant => ObjectSymbol.DiamondOpen.ToValue(),
            SymbolKind.Constructor => ObjectSymbol.Directory.ToValue(),
            SymbolKind.Record => ObjectSymbol.Color.ToValue(),
            SymbolKind.RecordStruct => ObjectSymbol.DiamondOpen.ToValue(),
            SymbolKind.Operator => ObjectSymbol.Operator.ToValue(),
            SymbolKind.Indexer => ObjectSymbol.Indexer.ToValue(),
            SymbolKind.Destructor => ObjectSymbol.Destructor.ToValue(),
            SymbolKind.LocalFunction => ObjectSymbol.LocalFunction.ToValue(),
            _ => ObjectSymbol.File.ToValue()
        };
    }

    /// <summary>
    /// 文档检索 — .md 文件语义搜索。
    /// </summary>
    /// <param name="query">搜索查询（自然语言）。</param>
    /// <param name="top_k">最大结果数。</param>
    /// <param name="include_source_text">包含块原文。</param>
    /// <param name="persist_dir">索引目录（默认自动发现 git 工作区）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含文档检索结果的工具结果。</returns>
    [McpTool(CodeToolNameEnumConstants.SearchDocument, "Document search: semantic search over .md files only. Returns matching markdown chunks.", "code_index")]
    public async Task<ToolResult> SearchDocumentAsync(
        [McpToolParameter("Search query (natural language)")] string query,
        [McpToolParameter("Maximum results", Required = false, DefaultValue = "10")] int top_k = 10,
        [McpToolParameter("Include source text in results")] bool include_source_text = false,
        [McpToolParameter("Index directory (default: auto-discover git workspace)")] string? persist_dir = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.QueryCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken, persist_dir).ConfigureAwait(false);
            var options = new SearchOptions {
                IncludeSourceText = include_source_text,
                FileType = "md"
            };
            var results = await _indexer.SearchSemanticAsync(query, top_k, cancellationToken, options).ConfigureAwait(false);
            if (results.Count == 0) {
                return ToolResultBuilder.Success().WithText($"No document matches for: \"{query}\"").Build();
            }
            var sb = FormatVectorResults(results, query, "document", include_source_text);
            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText($"search_document failed: {ex.Message}").Build();
        }
    }

    /// <summary>
    /// 符号索引精确匹配注入 — 查询看起来像符号名时，用符号索引查找定义并注入候选集。
    /// <para>向量搜索可能遗漏精确匹配的文件（嵌入向量不够近），符号索引直接查找弥补。</para>
    /// <para>精确名称匹配用高分注入，模糊匹配用中等分注入。</para>
    /// </summary>
    private async Task<IReadOnlyList<ChunkSearchResult>> InjectSymbolMatchesAsync(
        IReadOnlyList<ChunkSearchResult> vectorResults, string query, int maxResults, CancellationToken ct) {
        if (!LooksLikeSymbolName(query)) return vectorResults;

        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in vectorResults) existingFiles.Add(r.FilePath);

        var symbolResults = new List<ChunkSearchResult>(vectorResults);

        try {
            var searchResult = await _indexer.Searcher.SearchAsync(query, ct).ConfigureAwait(false);
            var exactMatches = new List<SymbolInfo>();
            var fuzzyMatches = new List<SymbolInfo>();

            foreach (var sym in searchResult.Items) {
                if (string.Equals(sym.Name, query, StringComparison.OrdinalIgnoreCase))
                    exactMatches.Add(sym);
                else
                    fuzzyMatches.Add(sym);
            }

            foreach (var sym in exactMatches.Take(maxResults)) {
                if (existingFiles.Contains(sym.FilePath)) continue;
                existingFiles.Add(sym.FilePath);
                symbolResults.Add(CreateInjectedResult(sym, SearchConfig.SymbolExactInjectionScore));
            }

            foreach (var sym in fuzzyMatches.Take(maxResults / 2)) {
                if (existingFiles.Contains(sym.FilePath)) continue;
                existingFiles.Add(sym.FilePath);
                symbolResults.Add(CreateInjectedResult(sym, SearchConfig.SymbolInjectionScore));
            }
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[symbol-inject] 符号搜索失败，跳过: {ex.Message}");
        }

        return symbolResults;
    }

    /// <summary>从 SymbolInfo 创建注入的 ChunkSearchResult。</summary>
    private static ChunkSearchResult CreateInjectedResult(SymbolInfo sym, float score) => new() {
        ChunkId = $"symbol:{sym.FullyQualifiedName}",
        FilePath = sym.FilePath,
        SymbolFqn = sym.FullyQualifiedName,
        StartLine = sym.StartLine,
        EndLine = sym.EndLine,
        Score = score,
        ContainedSymbolFqns = [sym.FullyQualifiedName]
    };

    /// <summary>查询是否看起来像符号名 — 无空格、长度>2、字母开头。</summary>
    private static bool LooksLikeSymbolName(string query) {
        if (query.Length <= 2) return false;
        if (!char.IsLetter(query[0])) return false;
        for (var i = 1; i < query.Length; i++) {
            if (!char.IsLetterOrDigit(query[i]) && query[i] != '_') return false;
        }
        return true;
    }

    /// <summary>
    /// GraphRAG 边扩展 — 对向量召回结果沿图谱边找邻居，加入候选集。
    /// <para>并行查图谱+并行查符号，2轮Task.WhenAll替代90串行调用。</para>
    /// </summary>
    private async Task<IReadOnlyList<ChunkSearchResult>> ExpandByGraphAsync(
        IReadOnlyList<ChunkSearchResult> results, int topK, CancellationToken ct) {
        if (results.Count == 0) return results;

        var existingFqns = new HashSet<string>(StringComparer.Ordinal);
        var fqnToScore = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var r in results) {
            existingFqns.Add(r.SymbolFqn);
            foreach (var fqn in r.ContainedSymbolFqns) {
                existingFqns.Add(fqn);
                fqnToScore.TryAdd(fqn, r.Score);
            }
        }

        var expanded = new List<ChunkSearchResult>(results);
        var expansionTarget = results.Count + topK;

        var fqnsToExpand = results.Take(3)
            .SelectMany(r => r.ContainedSymbolFqns.Take(2))
            .Where(f => !string.IsNullOrEmpty(f))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (fqnsToExpand.Count == 0) return expanded;

        var neighborFqns = await CollectNeighborFqnsAsync(fqnsToExpand, fqnToScore, existingFqns, ct).ConfigureAwait(false);

        var distinctNeighbors = neighborFqns
            .GroupBy(n => n.Fqn, StringComparer.Ordinal)
            .Select(g => g.First())
            .Take(topK)
            .ToList();
        if (distinctNeighbors.Count == 0) return expanded;

        await AddNeighborResultsAsync(expanded, distinctNeighbors, existingFqns, expansionTarget, ct).ConfigureAwait(false);
        return expanded;
    }

    private async Task<List<(string Fqn, float BaseScore)>> CollectNeighborFqnsAsync(
        List<string> fqnsToExpand,
        Dictionary<string, float> fqnToScore,
        HashSet<string> existingFqns,
        CancellationToken ct) {
        var graphTasks = fqnsToExpand.Select(async fqn => {
            var callees = await _indexer.CallGraph.GetCalleesAsync(fqn, ct).ConfigureAwait(false);
            var callers = await _indexer.CallGraph.GetCallersAsync(fqn, ct).ConfigureAwait(false);
            return (fqn, callees, callers);
        }).ToArray();
        await Task.WhenAll(graphTasks).ConfigureAwait(false);

        var neighborFqns = new List<(string Fqn, float BaseScore)>();
        foreach (var task in graphTasks) {
            var (fqn, callees, callers) = await task.ConfigureAwait(false);
            var baseScore = fqnToScore.GetValueOrDefault(fqn, 0.5f);
            foreach (var edge in callees.Take(2)) {
                if (!existingFqns.Contains(edge.CalleeSymbol))
                    neighborFqns.Add((edge.CalleeSymbol, baseScore));
            }
            foreach (var edge in callers.Take(2)) {
                if (!existingFqns.Contains(edge.CallerSymbol))
                    neighborFqns.Add((edge.CallerSymbol, baseScore));
            }
        }
        return neighborFqns;
    }

    private async Task AddNeighborResultsAsync(
        List<ChunkSearchResult> expanded,
        List<(string Fqn, float BaseScore)> distinctNeighbors,
        HashSet<string> existingFqns,
        int expansionTarget,
        CancellationToken ct) {
        var symTasks = distinctNeighbors.Select(async n => {
            var result = await _indexer.Searcher.SearchAsync(n.Fqn, ct).ConfigureAwait(false);
            return (n.BaseScore, result);
        }).ToArray();
        await Task.WhenAll(symTasks).ConfigureAwait(false);

        foreach (var task in symTasks) {
            var (baseScore, symResult) = await task.ConfigureAwait(false);
            if (expanded.Count >= expansionTarget) break;
            if (symResult.Items.Count == 0) continue;
            var sym = symResult.Items[0];
            if (!existingFqns.Add(sym.FullyQualifiedName)) continue;
            expanded.Add(new ChunkSearchResult {
                ChunkId = sym.FullyQualifiedName,
                FilePath = sym.FilePath,
                SymbolFqn = sym.FullyQualifiedName,
                StartLine = sym.StartLine,
                EndLine = sym.EndLine,
                Score = baseScore * 0.4f,
                ContainedSymbolFqns = [sym.FullyQualifiedName]
            });
        }
    }

    private async Task AppendGraphRelationsAsync(StringBuilder sb, string fqn, CancellationToken ct) {
        var callers = await _indexer.CallGraph.GetCallersAsync(fqn, ct).ConfigureAwait(false);
        var callees = await _indexer.CallGraph.GetCalleesAsync(fqn, ct).ConfigureAwait(false);
        if (callers.Count == 0 && callees.Count == 0) return;
        sb.AppendLine("   --- Triples ---");
        foreach (var c in callers.Take(3)) {
            sb.AppendLine($"   ({c.CallerSymbol}, calls, {fqn})");
        }
        foreach (var c in callees.Take(3)) {
            sb.AppendLine($"   ({fqn}, calls, {c.CalleeSymbol})");
        }
        sb.AppendLine("   --- End Triples ---");
    }

    private static StringBuilder FormatVectorResults(IReadOnlyList<ChunkSearchResult> results, string query, string mode, bool includeSource) {
        var sb = new StringBuilder();
        sb.AppendLine($"Found {results.Count} match(s) for: \"{query}\" (mode={mode})");
        sb.AppendLine();
        for (var i = 0; i < results.Count; i++) {
            var r = results[i];
            sb.AppendLine($"{i + 1}. [{r.Score:F4}] {r.SymbolFqn}");
            sb.AppendLine($"   {r.FilePath.Replace('\\', '/')}:{r.StartLine}-{r.EndLine}");
            if (includeSource && !string.IsNullOrEmpty(r.SourceText)) {
                sb.AppendLine("   --- Source ---");
                foreach (var line in r.SourceText.Split('\n')) {
                    sb.AppendLine($"   {line}");
                }
                sb.AppendLine("   --- End Source ---");
            }
        }
        return sb;
    }

    private Task EnsureLoadedAsync(CancellationToken ct, string? persistDir = null) => _indexer.EnsureIndexLoadedAsync(ct, persistDir);

    /// <summary>
    /// 生成"未找到"提示 — 索引为空时提示构建索引, 索引非空时提示符号名可能不匹配或索引陈旧
    /// </summary>
    private async Task<string> BuildNotFoundHintAsync(string symbolName, CancellationToken ct) {
        var stats = await _indexer.GetStatsAsync(ct).ConfigureAwait(false);
        if (stats.SymbolCount == 0)
            return $"\n\n💡 代码索引未构建（0 个符号）。用 code-index 工具构建索引后再试。";
        var age = DateTimeOffset.Now - stats.LastUpdated;
        var staleHint = age > FeatureFlagCatalog.GetTimeSpan("CodeIndexToolHandlers.AgeThresholdMs")
            ? $"\n   ⚠️ 索引可能陈旧（{age.TotalHours:F0} 小时前更新），用 code_index_rebuild 更新后再试。"
            : "\n   如最近修改了代码，用 code_index_rebuild 更新索引。";
        return $"\n\n💡 已索引 {stats.SymbolCount} 个符号（{stats.LastUpdated:yyyy-MM-dd HH:mm} 更新），但未找到 '{symbolName}'。" +
               $"\n   尝试用全限定名（如 Namespace.Class.Method）或用 code-index search 搜索。{staleHint}";
    }
}