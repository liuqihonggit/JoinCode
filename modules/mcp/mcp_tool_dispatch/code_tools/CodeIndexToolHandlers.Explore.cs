namespace McpToolDispatch;

/// <summary>CodeIndexToolHandlers — Explore 子命令（partial）。</summary>
public sealed partial class CodeIndexToolHandlers {
    /// <summary>
    /// 渐进式探索 C# 代码：符号索引 → 调用关系 → 源代码
    /// </summary>
    /// <param name="query">搜索查询（符号名称或关键字）</param>
    /// <param name="level">披露级别：index=仅符号索引，relationships=含调用图，source=含源代码</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含渐进式探索结果的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexExplore, "Progressively explore C# code: symbol index -> call relationships -> source code. AST index only.", "code_index")]
    public async Task<ToolResult> ExploreAsync(
        [McpToolParameter("Search query (symbol name or keyword)")] string query,
        [McpToolParameter("Disclosure level: index=symbol index only, relationships=with call graph, source=with source code")] string level = "index",
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.QueryCannotBeEmpty)).Build();
        }

        if (_disclosure is null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ProgressiveDisclosureNotEnabled)).Build();
        }

        var disclosureLevel = level.ToLowerInvariant() switch {
            "index" => DisclosureLevel.Index,
            "relationships" => DisclosureLevel.Relationships,
            "source" => DisclosureLevel.Source,
            _ => DisclosureLevel.Index
        };

        try {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var result = await _disclosure.DiscloseAsync(query, disclosureLevel, cancellationToken).ConfigureAwait(false);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(result.FormattedContent);
            sb.AppendLine();
            sb.AppendLine($"---");
            sb.AppendLine(L.T(StringKey.DisclosureLevelInfo, result.Level, result.EstimatedTokens));

            if (result.HasMoreDetails) {
                sb.AppendLine(L.T(StringKey.NeedMoreInfoHint, ObjectSymbol.DiamondFilled.ToValue(), result.Level == DisclosureLevel.Index ? "relationships" : "source"));
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ProgressiveExploreFailed, ex.Message)).Build();
        }
    }
    /// <summary>
    /// 语义搜索代码块 — 通过向量嵌入按语义相似度召回（找类似代码，不是精确匹配）。
    /// </summary>
    /// <param name="query">自然语言查询或代码片段</param>
    /// <param name="top_k">返回结果数上限</param>
    /// <param name="include_source_text">是否返回匹配块原文（函数源码）</param>
    /// <param name="include_parent_document">是否返回父文档原文（类/文件完整源码）</param>
    /// <param name="include_graph">是否返回知识图谱关联（调用方/被调用方），默认 true</param>
    /// <param name="file_type">文件类型过滤@过滤（扩展名不含点，如 "cs"/"md"），null=全部</param>
    /// <param name="namespace_filter">命名空间过滤（前缀匹配，如 "JoinCode.CodeIndex"），null=全部</param>
    /// <param name="symbol_kind">符号类型过滤（如 "Method"/"Class"），null=全部</param>
    /// <param name="persist_dir">持久化目录路径，用于从外部位置加载索引。null=自动发现 git 工作区</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含匹配代码块列表的工具结果</returns>
    [McpTool(CodeToolNameEnumConstants.CodeIndexSearchSemantic, "Semantic search code blocks via vector embeddings. Find similar code by meaning, not exact text match. Returns metadata (file path, line range, symbol name, similarity score). Set include_source_text=true to get matched block source code. Set include_parent_document=true to get parent class/file source. Set include_graph=true to get caller/callee relations.", "code_index")]
    public async Task<ToolResult> SearchSemanticAsync(
        [McpToolParameter("Natural language query or code snippet (e.g. 'find authentication logic', 'rate limiting implementation')")] string query,
        [McpToolParameter("Maximum number of results to return", Required = false, DefaultValue = "20")] int top_k = 20,
        [McpToolParameter("Include matched block source text (function code) in results", Required = false, DefaultValue = "false")] bool include_source_text = false,
        [McpToolParameter("Include parent document (class/file) source text in results for full context", Required = false, DefaultValue = "false")] bool include_parent_document = false,
        [McpToolParameter("Include knowledge graph triples (caller,calls,callee). GraphRAG: vector recall + graph triples correct AI cognition", Required = false, DefaultValue = "true")] bool include_graph = true,
        [McpToolParameter("Filter by file extension without dot, e.g. 'cs' for C# only, 'md' for Markdown only. Default null = all file types", Required = false)] string? file_type = null,
        [McpToolParameter("Filter by namespace prefix, e.g. 'JoinCode.CodeIndex' for code in that namespace only. Default null = all namespaces", Required = false)] string? namespace_filter = null,
        [McpToolParameter("Filter by symbol kind, e.g. 'Method' for methods only, 'Class' for classes only. Default null = all kinds", Required = false)] string? symbol_kind = null,
        [McpToolParameter("Persistence directory path to load index from. Default null = auto-discover git workspace root", Required = false)] string? persist_dir = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.QueryCannotBeEmpty)).Build();
        }

        try {
            await EnsureLoadedAsync(cancellationToken, persist_dir).ConfigureAwait(false);
            var options = new SearchOptions {
                IncludeSourceText = include_source_text,
                IncludeParentDocument = include_parent_document,
                FileType = file_type,
                Namespace = namespace_filter,
                SymbolKind = symbol_kind
            };
            var oversampleK = SearchConfig.ComputeOversampleK(top_k);
            var rawResults = await _indexer.SearchSemanticAsync(query, oversampleK, cancellationToken, options).ConfigureAwait(false);
            var withSymbols = await InjectSymbolMatchesAsync(rawResults, query, oversampleK, cancellationToken).ConfigureAwait(false);
            var expanded = include_graph
                ? await ExpandByGraphAsync(withSymbols, top_k, cancellationToken).ConfigureAwait(false)
                : withSymbols;
            var results = await SemanticSearchReranker.RerankAsync(
                query, expanded, top_k, _indexer.CallGraph, cancellationToken).ConfigureAwait(false);

            if (results.Count == 0) {
                var stats = await _indexer.GetStatsAsync(cancellationToken).ConfigureAwait(false);
                if (stats.SymbolCount == 0) {
                    return ToolResultBuilder.Success().WithText(
                        $"当前为无索引状态 — 未找到任何已构建的代码索引。\n" +
                        $"查询: \"{query}\"\n\n" +
                        "要构建索引，请调用 code_index_rebuild 工具：\n" +
                        "  code_index_rebuild(workspace_root=\"<你的工作区根目录路径>\")\n" +
                        "构建完成后再次调用 code_index_search_semantic 即可进行语义搜索。"
                    ).Build();
                }
                return ToolResultBuilder.Success().WithText(
                    $"已索引 {stats.SymbolCount} 个符号，但未找到与 \"{query}\" 语义相似的代码块。\n" +
                    "建议：换用不同关键词，或调用 code_index_search 进行精确符号搜索。"
                ).Build();
            }

            var sb = new StringBuilder();
            var seenFqns = new HashSet<string>(StringComparer.Ordinal);
            sb.AppendLine($"Found {results.Count} semantically similar code block(s) for: \"{query}\"");
            sb.AppendLine();

            for (var i = 0; i < results.Count; i++) {
                var r = results[i];
                sb.AppendLine($"{i + 1}. [{r.Score:F4}] {r.SymbolFqn}");
                sb.AppendLine($"   {r.FilePath.Replace('\\', '/')}:{r.StartLine}-{r.EndLine}");

                if (include_source_text && !string.IsNullOrEmpty(r.SourceText)) {
                    sb.AppendLine($"   --- Source ---");
                    var sourceLines = r.SourceText.Split('\n');
                    foreach (var line in sourceLines) {
                        sb.AppendLine($"   {line}");
                    }
                    sb.AppendLine($"   --- End Source ---");
                }

                if (include_parent_document && !string.IsNullOrEmpty(r.ParentDocumentText)) {
                    sb.AppendLine($"   --- Parent: {r.ParentSymbolFqn} ({r.ParentStartLine}-{r.ParentEndLine}) ---");
                    var parentLines = r.ParentDocumentText.Split('\n');
                    var previewLines = parentLines.Length > 50
                        ? parentLines.Take(50).Concat(new[] { $"... ({parentLines.Length} lines total)" })
                        : parentLines;
                    foreach (var line in previewLines) {
                        sb.AppendLine($"   {line}");
                    }
                    sb.AppendLine($"   --- End Parent ---");
                }

                if (include_graph && r.ContainedSymbolFqns.Count > 0) {
                    var graphWritten = false;
                    var FqnLimit = FeatureFlagCatalog.GetInt("CodeIndexToolHandlers.FqnLimit"); // yaml默认 5
                    var EdgeLimit = FeatureFlagCatalog.GetInt("CodeIndexToolHandlers.EdgeLimit"); // yaml默认 2
                    var fqnProcessed = 0;
                    foreach (var fqn in r.ContainedSymbolFqns) {
                        if (fqnProcessed >= FqnLimit) break;
                        if (!seenFqns.Add(fqn)) continue;
                        fqnProcessed++;

                        var callers = await _indexer.CallGraph.GetCallersAsync(fqn, cancellationToken).ConfigureAwait(false);
                        var callees = await _indexer.CallGraph.GetCalleesAsync(fqn, cancellationToken).ConfigureAwait(false);

                        if (callers.Count == 0 && callees.Count == 0) continue;
                        if (!graphWritten) {
                            sb.AppendLine("   --- Triples ---");
                            graphWritten = true;
                        }

                        foreach (var c in callers.Take(EdgeLimit)) {
                            sb.AppendLine($"   ({c.CallerSymbol}, calls, {fqn})");
                        }
                        foreach (var c in callees.Take(EdgeLimit)) {
                            sb.AppendLine($"   ({fqn}, calls, {c.CalleeSymbol})");
                        }
                    }
                    if (graphWritten) {
                        sb.AppendLine("   --- End Triples ---");
                    }
                }

                sb.AppendLine();
            }

            return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
        } catch (Exception ex) {
            return ToolResultBuilder.Error().WithText($"Semantic search failed: {ex.Message}").Build();
        }
    }
}
