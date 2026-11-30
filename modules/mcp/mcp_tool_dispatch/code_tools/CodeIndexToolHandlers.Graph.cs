namespace McpToolDispatch;

/// <summary>CodeIndexToolHandlers — Graph 子命令（partial）。</summary>
public sealed partial class CodeIndexToolHandlers {
    /// <summary>
    /// 查找指定 C# 符号的定义位置
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含符号定义位置信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexFindDefinition, "Find the definition location of a C# symbol in AST index", "code_index")]
    public async Task<ToolResult> FindDefinitionAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var definition = await _indexer.Searcher.FindDefinitionAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (definition is null) {
                var hint = await BuildNotFoundHintAsync(symbol_name, cancellationToken).ConfigureAwait(false);
                return ToolResultBuilder.Success().WithText(L.T(StringKey.SymbolDefinitionNotFound, symbol_name) + hint).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.LabelSymbolDefinition, definition.Name));
            sb.AppendLine(L.T(StringKey.SyncLabelType, definition.Kind));
            sb.AppendLine(L.T(StringKey.LabelLocation, definition.FilePath, definition.StartLine));

            if (!string.IsNullOrEmpty(definition.ParentSymbol)) {
                sb.AppendLine(L.T(StringKey.LabelParentSymbol, definition.ParentSymbol));
            }

            if (!string.IsNullOrEmpty(definition.Namespace)) {
                sb.AppendLine(L.T(StringKey.LabelNamespace, definition.Namespace));
            }

            if (!string.IsNullOrEmpty(definition.Accessibility)) {
                sb.AppendLine(L.T(StringKey.LabelAccessModifier, definition.Accessibility));
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindDefinitionFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 查找指定 C# 符号的所有引用
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="limit">最大返回引用数（默认 5，传更大值获取更多）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含符号所有引用位置的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexFindReferences, "Find all references to a C# symbol in AST index", "code_index")]
    public async Task<ToolResult> FindReferencesAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        [McpToolParameter("Maximum references to return (default 5, pass larger to see more)")] int limit = 5,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var references = await _indexer.Searcher.FindReferencesAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (references.Count == 0) {
                var hint = await BuildNotFoundHintAsync(symbol_name, cancellationToken).ConfigureAwait(false);
                return ToolResultBuilder.Success().WithText(L.T(StringKey.SymbolReferencesNotFound, symbol_name) + hint).Build();
            }

            var sb = new System.Text.StringBuilder();
            var totalCount = references.Count;
            var (toShow, hasMore, _) = LineRangeReader.Slice(references, 0, limit);
            sb.AppendLine(L.T(StringKey.FoundReferencesCount, totalCount));
            sb.AppendLine();

            var grouped = toShow.GroupBy(r => r.FilePath);

            foreach (var group in grouped) {
                sb.AppendLine($"{ObjectSymbol.File.ToValue()} {group.Key}");

                foreach (var symbol in group.OrderBy(s => s.StartLine)) {
                    sb.AppendLine($"   {L.T(StringKey.LabelLine, symbol.StartLine, FormatSymbolKind(symbol.Kind), symbol.Name)}");
                }

                sb.AppendLine();
            }

            if (hasMore)
                sb.AppendLine($"... and {totalCount - limit} more (pass limit={totalCount} to see all)");

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindReferencesFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 查找指定 C# 符号的所有调用方
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="limit">最大返回调用方数（默认 5，传更大值获取更多）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含所有调用方信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetCallers, "Find all callers of a specified C# symbol in AST index", "code_index")]
    public async Task<ToolResult> GetCallersAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        [McpToolParameter("Maximum callers to return (default 5, pass larger to see more)")] int limit = 5,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var callers = await _indexer.CallGraph.GetCallersAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (callers.Count == 0) {
                var hint = await BuildNotFoundHintAsync(symbol_name, cancellationToken).ConfigureAwait(false);
                return ToolResultBuilder.Success().WithText(L.T(StringKey.CallersNotFound, symbol_name) + hint).Build();
            }

            var sb = new System.Text.StringBuilder();
            var totalCount = callers.Count;
            var (toShow, hasMore, _) = LineRangeReader.Slice(callers, 0, limit);
            sb.AppendLine(L.T(StringKey.CallersOfSymbol, symbol_name, totalCount));
            sb.AppendLine();

            for (var i = 0; i < toShow.Count; i++) {
                var edge = toShow[i];
                sb.AppendLine($"{i + 1}. {edge.CallerSymbol} [{edge.CallKind}]");
                sb.AppendLine($"   {L.T(StringKey.LabelCallSite, edge.CallSiteFilePath, edge.CallSiteLine)}");
                sb.AppendLine();
            }

            if (hasMore)
                sb.AppendLine($"... and {totalCount - limit} more (pass limit={totalCount} to see all)");

            sb.AppendLine("Triples:");
            foreach (var edge in toShow)
                sb.AppendLine($"  ({edge.CallerSymbol}, calls, {symbol_name})");

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindCallersFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 查找指定 C# 符号调用的所有被调用方
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="limit">最大返回被调用方数（默认 5，传更大值获取更多）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含所有被调用方信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetCallees, "Find all callees invoked by a specified C# symbol in AST index", "code_index")]
    public async Task<ToolResult> GetCalleesAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        [McpToolParameter("Maximum callees to return (default 5, pass larger to see more)")] int limit = 5,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var callees = await _indexer.CallGraph.GetCalleesAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (callees.Count == 0) {
                var hint = await BuildNotFoundHintAsync(symbol_name, cancellationToken).ConfigureAwait(false);
                return ToolResultBuilder.Success().WithText(L.T(StringKey.CalleesNotFound, symbol_name) + hint).Build();
            }

            var sb = new System.Text.StringBuilder();
            var totalCount = callees.Count;
            var (toShow, hasMore, _) = LineRangeReader.Slice(callees, 0, limit);
            sb.AppendLine(L.T(StringKey.CalleesOfSymbol, symbol_name, totalCount));
            sb.AppendLine();

            for (var i = 0; i < toShow.Count; i++) {
                var edge = toShow[i];
                sb.AppendLine($"{i + 1}. {edge.CalleeSymbol} [{edge.CallKind}]");
                sb.AppendLine($"   {L.T(StringKey.LabelCallSite, edge.CallSiteFilePath, edge.CallSiteLine)}");
                sb.AppendLine();
            }

            if (hasMore)
                sb.AppendLine($"... and {totalCount - limit} more (pass limit={totalCount} to see all)");

            sb.AppendLine("Triples:");
            foreach (var edge in toShow)
                sb.AppendLine($"  ({symbol_name}, calls, {edge.CalleeSymbol})");

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindCalleesFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 查找两个符号之间的调用链
    /// </summary>
    /// <param name="from">起始符号名称</param>
    /// <param name="to">目标符号名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含调用链路径的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetCallChain, "Find the call chain between two symbols", "code_index")]
    public async Task<ToolResult> GetCallChainAsync(
        [McpToolParameter("Source symbol name")] string from,
        [McpToolParameter("Target symbol name")] string to,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(from)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FromCannotBeEmpty)).Build();
        }

        if (string.IsNullOrWhiteSpace(to)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ToCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var chain = await _indexer.CallGraph.GetCallChainAsync(from, to, cancellationToken).ConfigureAwait(false);

            if (chain.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.CallChainNotFound, from, to)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.CallChainSteps, from, to, chain.Count));
            sb.AppendLine();

            for (var i = 0; i < chain.Count; i++) {
                var edge = chain[i];
                sb.AppendLine($"{i + 1}. {edge.CallerSymbol} → {edge.CalleeSymbol} [{edge.CallKind}]");
                sb.AppendLine($"   {L.T(StringKey.LabelLocation, edge.CallSiteFilePath, edge.CallSiteLine)}");
                sb.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindCallChainFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 分析修改指定符号的影响范围
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含受影响符号列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetImpactScope, "Analyze the impact scope of modifying a symbol", "code_index")]
    public async Task<ToolResult> GetImpactScopeAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var scope = await _indexer.CallGraph.GetImpactScopeAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (scope.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.ModifyNoImpact, symbol_name)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.ImpactScopeOfSymbol, symbol_name, scope.Count));
            sb.AppendLine();

            for (var i = 0; i < scope.Count; i++) {
                sb.AppendLine($"{i + 1}. {scope[i]}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ImpactScopeAnalysisFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 查找继承或实现指定符号的所有类型
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含所有继承者信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetInheritors, "Find types that inherit or implement a specified symbol", "code_index")]
    public async Task<ToolResult> GetInheritorsAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var inheritors = await _indexer.DependencyGraph.GetInheritorsAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (inheritors.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.InheritorsNotFound, symbol_name)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.InheritorsOfSymbol, symbol_name, inheritors.Count));
            sb.AppendLine();

            for (var i = 0; i < inheritors.Count; i++) {
                var edge = inheritors[i];
                sb.AppendLine($"{i + 1}. {edge.SourceSymbol} [{edge.DependencyKind}]");
                sb.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindInheritorsFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 查找指定符号的依赖项
    /// </summary>
    /// <param name="symbol_name">符号名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含所有依赖项信息的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetDependencies, "Find dependencies of a specified symbol", "code_index")]
    public async Task<ToolResult> GetDependenciesAsync(
        [McpToolParameter("Symbol name")] string symbol_name,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(symbol_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolNameCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var deps = await _indexer.DependencyGraph.GetDependenciesAsync(symbol_name, cancellationToken).ConfigureAwait(false);

            if (deps.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.DependenciesNotFound, symbol_name)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.DependenciesOfSymbol, symbol_name, deps.Count));
            sb.AppendLine();

            for (var i = 0; i < deps.Count; i++) {
                var edge = deps[i];
                sb.AppendLine($"{i + 1}. → {edge.TargetSymbol} [{edge.DependencyKind}]");
                sb.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FindDependenciesFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 分析修改指定文件后受影响的文件
    /// </summary>
    /// <param name="file_path">文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含受影响文件列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetAffectedFiles, "Analyze files affected by modifying a specified file", "code_index")]
    public async Task<ToolResult> GetAffectedFilesAsync(
        [McpToolParameter("File path")] string file_path,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(file_path)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FilePathCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var files = await _indexer.DependencyGraph.GetAffectedFilesAsync(file_path, cancellationToken).ConfigureAwait(false);

            if (files.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.ModifyFileNoImpact, file_path)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.AffectedFilesOfModify, file_path, files.Count));
            sb.AppendLine();

            for (var i = 0; i < files.Count; i++) {
                sb.AppendLine($"{i + 1}. {files[i]}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.AffectedFilesAnalysisFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 分析修改指定文件后受影响的项目
    /// </summary>
    /// <param name="file_path">文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含受影响项目列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexGetAffectedProjects, "Analyze projects affected by modifying a specified file", "code_index")]
    public async Task<ToolResult> GetAffectedProjectsAsync(
        [McpToolParameter("File path")] string file_path,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(file_path)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.FilePathCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var projects = await _indexer.ProjectDependencyGraph.GetAffectedProjectsAsync(file_path, cancellationToken).ConfigureAwait(false);

            if (projects.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.ModifyFileNoProjectImpact, file_path)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.AffectedProjectsOfModify, file_path, projects.Count));
            sb.AppendLine();

            for (var i = 0; i < projects.Count; i++) {
                sb.AppendLine($"{i + 1}. {projects[i]}");
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.AffectedProjectsAnalysisFailed, ex.Message)).Build();
        }
    }
}
