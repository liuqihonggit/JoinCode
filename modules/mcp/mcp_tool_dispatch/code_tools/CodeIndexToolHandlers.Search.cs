namespace McpToolDispatch;

/// <summary>CodeIndexToolHandlers — Search 子命令（partial）。</summary>
public sealed partial class CodeIndexToolHandlers {
    /// <summary>
    /// 搜索 C# AST 符号（类、方法、属性等），仅搜索已解析的 .cs 文件
    /// </summary>
    /// <param name="query">搜索查询（支持 FTS5 全文搜索语法）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含匹配符号列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexSearch, "C# AST symbol search ONLY. Searches indexed C# code symbols (classes, methods, properties, etc.) from parsed .cs files. Do NOT use for config files, docs, JSON, YAML, or non-C# content - use grep/glob instead.", "code_index")]
    public async Task<ToolResult> SearchAsync(
        [McpToolParameter("Search query (supports FTS5 full-text search syntax)")] string query,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.QueryCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var result = await _indexer.Searcher.SearchAsync(query, cancellationToken).ConfigureAwait(false);

            if (result.Items.Count == 0) {
                return ToolResultBuilder.Success().WithText(L.T(StringKey.NoMatchingSymbols, query)).Build();
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T(StringKey.FoundSymbolsCount, result.TotalCount, result.ElapsedMs));
            sb.AppendLine();

            for (var i = 0; i < Math.Min(result.Items.Count, 30); i++) {
                var symbol = result.Items[i];
                sb.AppendLine($"{i + 1}. {FormatSymbolKind(symbol.Kind)} {symbol.Name}");
                sb.AppendLine($"   {L.T(StringKey.LabelLocation, symbol.FilePath, symbol.StartLine)}");

                if (!string.IsNullOrEmpty(symbol.ParentSymbol)) {
                    sb.AppendLine($"   {L.T(StringKey.LabelParentSymbol, symbol.ParentSymbol)}");
                }

                if (!string.IsNullOrEmpty(symbol.Namespace)) {
                    sb.AppendLine($"   {L.T(StringKey.LabelNamespace, symbol.Namespace)}");
                }

                sb.AppendLine();
            }

            if (result.Items.Count > 30) {
                sb.AppendLine(L.T(StringKey.MoreResults, result.Items.Count - 30));
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SymbolSearchFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 综合检索 C# 符号：模糊匹配符号后 AST 提取引用及调用方/被调用方
    /// </summary>
    /// <param name="pattern">匹配符号名称/全限定名的正则模式（rg 风格）</param>
    /// <param name="max_token_budget">结果的最大 token 预算</param>
    /// <param name="include_ast">是否包含 AST 展开（引用及调用方/被调用方）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含匹配符号、引用、调用方和被调用方的综合检索结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexSearchComprehensive, "C# AST comprehensive search ONLY. Fuzzy match C# symbols then AST-extract references + callers/callees. Do NOT use for config, docs, JSON, YAML, or non-C# content - use grep/glob instead.", "code_index")]
    public async Task<ToolResult> SearchComprehensiveAsync(
        [McpToolParameter("Regex pattern to fuzzy match symbol name/FQN (rg-style, e.g. 'User*' or 'Get.*Name')")] string pattern,
        [McpToolParameter("Max token budget for result (approx 4 chars/token, truncated if exceeded, default 2000)")] int max_token_budget = 2000,
        [McpToolParameter("Include AST expansion (references + callers/callees). Set false to only return symbol matches, saving tokens for non-code queries. Default true.")] bool include_ast = true,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(pattern)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.QueryCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var result = await _indexer.SearchComprehensiveAsync(pattern, max_token_budget, cancellationToken, include_ast).ConfigureAwait(false);

            // 真正无匹配符号 (TotalMatchedCount==0): 返回空结果提示
            // 注意: 不能用 MatchedSymbols.Count==0 判断,因为预算过小会截断到 0,但实际有匹配
            if (result.TotalMatchedCount == 0) {
                var emptySb = new System.Text.StringBuilder();
                emptySb.AppendLine(L.T(StringKey.NoMatchingSymbols, pattern));
                emptySb.AppendLine($"耗时: {result.ElapsedMs}ms");
                return ToolResultBuilder.Success().WithText(emptySb.ToString()).Build();
            }

            var sb = new System.Text.StringBuilder();
            AppendComprehensiveSummary(sb, max_token_budget, result);
            AppendMatchedSymbols(sb, result);
            AppendReferences(sb, result);
            AppendCallEdges(sb, "=== 调用方 ===", result.Callers, caller: true);
            AppendCallEdges(sb, "=== 被调用方 ===", result.Callees, caller: false);
            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText($"综合检索失败: {ex.Message}").Build();
        }
    }

    private static void AppendComprehensiveSummary(
        System.Text.StringBuilder sb, int max_token_budget,
        JoinCode.Abstractions.CodeIndex.ComprehensiveSearchResult result) {
        sb.AppendLine($"综合检索完成: 匹配 {result.MatchedSymbols.Count} 个符号, 引用 {result.References.Count} 个, 调用方 {result.Callers.Count} 个, 被调用方 {result.Callees.Count} 个");
        sb.AppendLine($"预估 token: {result.EstimatedTokens} / {max_token_budget} (预算), 耗时: {result.ElapsedMs}ms");
        if (result.TotalMatchedCount > result.MatchedSymbols.Count) {
            sb.AppendLine($"⚠ 匹配数超过候选上限,实际共 {result.TotalMatchedCount} 个,仅显示前 {result.MatchedSymbols.Count} 个,建议缩小 pattern 范围");
        }
        if (result.Truncated) {
            sb.AppendLine($"⚠ 结果已截断(达 token 预算上限,已截断 {result.TruncatedCount} 条,优先级: matched > references > callers > callees),建议缩小 pattern 或提高 max_token_budget");
        }
        sb.AppendLine();
    }

    private static void AppendMatchedSymbols(
        System.Text.StringBuilder sb, JoinCode.Abstractions.CodeIndex.ComprehensiveSearchResult result) {
        sb.AppendLine("=== 匹配符号 ===");
        for (var i = 0; i < result.MatchedSymbols.Count; i++) {
            var symbol = result.MatchedSymbols[i];
            sb.AppendLine($"{i + 1}. {FormatSymbolKind(symbol.Kind)} {symbol.Name}");
            sb.AppendLine($"   {L.T(StringKey.LabelLocation, symbol.FilePath, symbol.StartLine)}");
            if (!string.IsNullOrEmpty(symbol.ParentSymbol)) {
                sb.AppendLine($"   {L.T(StringKey.LabelParentSymbol, symbol.ParentSymbol)}");
            }
        }
        sb.AppendLine();
    }

    private static void AppendReferences(
        System.Text.StringBuilder sb, JoinCode.Abstractions.CodeIndex.ComprehensiveSearchResult result) {
        if (result.References.Count == 0) return;
        sb.AppendLine("=== 引用 ===");
        for (var i = 0; i < result.References.Count; i++) {
            var symbol = result.References[i];
            sb.AppendLine($"{i + 1}. {FormatSymbolKind(symbol.Kind)} {symbol.Name}");
            sb.AppendLine($"   {L.T(StringKey.LabelLocation, symbol.FilePath, symbol.StartLine)}");
        }
        sb.AppendLine();
    }

    private static void AppendCallEdges(
        System.Text.StringBuilder sb, string title,
        IReadOnlyList<JoinCode.Abstractions.CodeIndex.CallEdge> edges, bool caller) {
        if (edges.Count == 0) return;
        sb.AppendLine(title);
        for (var i = 0; i < edges.Count; i++) {
            var edge = edges[i];
            var symbol = caller ? edge.CallerSymbol : edge.CalleeSymbol;
            sb.AppendLine($"{i + 1}. {symbol} [{edge.CallKind}]");
            sb.AppendLine($"   {L.T(StringKey.LabelCallSite, edge.CallSiteFilePath, edge.CallSiteLine)}");
        }
        sb.AppendLine();
    }

}
