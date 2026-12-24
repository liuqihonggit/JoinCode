namespace JoinCode.CodeIndex.Parsing;

/// <summary>
/// 按固定行数切块 — 向量嵌入用，预嵌入 AST 符号 FQN 组成知识图谱。
/// <para>与 CSharpSymbolExtractor 的 AST 符号切块互补：</para>
/// <para>  向量索引 = 固定行数块（粗粒度，快速召回，~400行/块）</para>
/// <para>  符号索引 = AST 符号（细粒度，精确查询，调用图/依赖图）</para>
/// <para>  关联方式 = 块内预嵌入 ContainedSymbolFqns，搜索时直接查图谱</para>
/// <para>Span 优化：用 ReadOnlySpan 切片替代 Split+Join，消除中间 string[] 分配。</para>
/// </summary>
public static class LineBasedChunkExtractor {

    /// <summary>
    /// 父文档定位信息 — 用于关联固定行数块到父文档（类/文件级源码）。
    /// </summary>
    public readonly record struct ParentLocation(string FilePath, int StartLine, int EndLine, string SymbolFqn);

    /// <summary>
    /// 按固定行数切块，每块记录覆盖的 AST 符号 FQN。
    /// <para>Span 优化：遍历一次记录行起始偏移，按偏移 Slice 取块文本，0 中间 GC。</para>
    /// <para>重叠切块：相邻块有 overlap 行重叠，避免函数被切断在块边界。步长=chunkSize-overlap。</para>
    /// </summary>
    /// <param name="filePath">文件路径。</param>
    /// <param name="sourceCode">源代码文本。</param>
    /// <param name="symbols">该文件的 AST 符号列表（用于预嵌入 FQN）。</param>
    /// <param name="parentLocations">该文件的父文档定位信息列表（用于关联块的父文档）。</param>
    /// <param name="chunkSize">每块行数。必须从 CodeIndexHyperParams 传入，-1=未设置将抛异常。</param>
    /// <param name="overlap">相邻块重叠行数。必须从 CodeIndexHyperParams 传入，-1=未设置将抛异常。</param>
    /// <param name="languageId">语言标识。</param>
    /// <returns>代码块列表。</returns>
    public static IReadOnlyList<ChunkInfo> Extract(
        string filePath,
        string sourceCode,
        IReadOnlyList<SymbolInfo> symbols,
        IReadOnlyList<ParentLocation>? parentLocations = null,
        int chunkSize = -1,
        int overlap = -1,
        string languageId = "c-sharp") {
        if (chunkSize <= 0) {
            throw new ArgumentOutOfRangeException(nameof(chunkSize),
                "chunkSize 必须从 CodeIndexHyperParams 传入正值，当前值=" + chunkSize + "。超参数统一存放见 CodeIndexHyperParams.cs");
        }
        if (overlap < 0) {
            throw new ArgumentOutOfRangeException(nameof(overlap),
                "overlap 必须从 CodeIndexHyperParams 传入非负值，当前值=" + overlap + "。超参数统一存放见 CodeIndexHyperParams.cs");
        }
        if (string.IsNullOrEmpty(sourceCode)) return [];

        var span = sourceCode.AsSpan();

        var lineStarts = new List<int>(Math.Min(span.Length / 40 + 1, 1024)) { 0 };
        for (var i = 0; i < span.Length; i++) {
            if (span[i] == '\n') lineStarts.Add(i + 1);
        }
        var totalLines = lineStarts.Count;
        if (totalLines == 0) return [];

        var step = chunkSize - Math.Clamp(overlap, 0, chunkSize - 1);
        var estimatedChunks = (totalLines + step - 1) / step;
        var chunks = new List<ChunkInfo>(estimatedChunks);

        for (var start = 0; start < totalLines; start += step) {
            var end = Math.Min(start + chunkSize - 1, totalLines - 1);
            var startLine = start + 1;
            var endLine = end + 1;

            var startOffset = lineStarts[start];
            var endOffset = (end + 1 < totalLines) ? lineStarts[end + 1] - 1 : span.Length;
            var length = endOffset - startOffset;
            if (length <= 0) continue;
            var chunkSpan = span.Slice(startOffset, length);
            if (chunkSpan.IsWhiteSpace()) continue;

            chunks.Add(CreateChunk(filePath, languageId, chunkSpan, startLine, endLine, symbols, parentLocations));
        }

        return chunks;
    }

    private static ChunkInfo CreateChunk(
        string filePath,
        string languageId,
        ReadOnlySpan<char> chunkSpan,
        int startLine,
        int endLine,
        IReadOnlyList<SymbolInfo> symbols,
        IReadOnlyList<ParentLocation>? parentLocations) {
        var sourceText = chunkSpan.ToString();
        var contentHash = HashUtility.ComputeContentHash(sourceText);
        var chunkId = ChunkId.From(HashUtility.ComputeContentHash($"{filePath}|{startLine}|{endLine}|{contentHash}"));

        var containedFqns = new List<string>();
        var containedKinds = 0;
        foreach (var s in symbols) {
            if (s.StartLine <= endLine && s.EndLine >= startLine) {
                containedFqns.Add(s.FullyQualifiedName);
                containedKinds |= 1 << (int)s.Kind;
            }
        }

        var parent = FindParentLocation(parentLocations, startLine, endLine);

        return new ChunkInfo {
            ChunkId = chunkId,
            SymbolFqn = $"{Path.GetFileName(filePath)}:{startLine}-{endLine}",
            Kind = SymbolKind.Document,
            FilePath = filePath,
            StartLine = startLine,
            EndLine = endLine,
            LanguageId = languageId,
            ContentHash = contentHash,
            SourceText = sourceText,
            ContainedSymbolFqns = containedFqns,
            ContainedSymbolKinds = containedKinds,
            ParentFilePath = parent?.FilePath,
            ParentStartLine = parent?.StartLine ?? 0,
            ParentEndLine = parent?.EndLine ?? 0,
            ParentSymbolFqn = parent?.SymbolFqn,
        };
    }

    /// <summary>
    /// 查找包含指定行号范围的父文档定位信息 — 优先返回最小包含范围（最精确匹配）。
    /// </summary>
    private static ParentLocation? FindParentLocation(
        IReadOnlyList<ParentLocation>? parentLocations,
        int chunkStartLine,
        int chunkEndLine) {
        if (parentLocations is null || parentLocations.Count == 0) return null;
        ParentLocation? best = null;
        var bestSpan = int.MaxValue;
        foreach (var pd in parentLocations) {
            if (pd.StartLine <= chunkStartLine && pd.EndLine >= chunkEndLine) {
                var span = pd.EndLine - pd.StartLine;
                if (span < bestSpan) {
                    bestSpan = span;
                    best = pd;
                }
            }
        }
        return best;
    }
}
