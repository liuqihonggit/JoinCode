
namespace Core.Context.Collapse;

/// <summary>
/// 上下文折叠服务实现：识别并折叠内容中的可折叠段，生成摘要以降低 token 用量
/// </summary>
public sealed partial class ContextCollapseService : ServiceEntity, IContextCollapseService {
    private readonly ILogger<ContextCollapseService>? _logger;

    /// <summary>
    /// 构造上下文折叠服务
    /// </summary>
    /// <param name="logger">可选的日志记录器</param>
    public ContextCollapseService(ILogger<ContextCollapseService>? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 折叠指定内容中的可折叠段
    /// </summary>
    /// <param name="content">待折叠的原始内容</param>
    /// <param name="options">折叠选项，为 null 时使用平衡策略</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>折叠结果</returns>
    public async Task<ContextCollapseResult> CollapseAsync(
        string content,
        ContextCollapseOptions? options = null,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(content);
        options ??= ContextCollapseOptions.Balanced;

        try {
            var segments = await IdentifyCollapsibleSegmentsAsync(content, options, cancellationToken).ConfigureAwait(false);
            var originalTokenCount = EstimateTokenCount(content);
            if (segments.Count == 0) {
                _logger?.LogDebug("未发现可折叠段");
                return BuildUncollapsedResult(content, originalTokenCount, 0, options);
            }

            var eligibleSegments = segments
                .Where(s => s.CollapsePriority >= options.MinCollapsePriority && s.TokenCount >= options.MinSegmentTokenCount)
                .OrderByDescending(s => s.CollapsePriority)
                .Take(options.MaxSegmentsToCollapse)
                .ToList();
            if (eligibleSegments.Count == 0) {
                _logger?.LogDebug("没有满足折叠条件的段");
                return BuildUncollapsedResult(content, originalTokenCount, segments.Count, options);
            }

            var (collapsedContent, collapsedSegmentInfos) =
                await CollapseEligibleSegmentsAsync(content, eligibleSegments, options, cancellationToken).ConfigureAwait(false);
            var collapsedTokenCount = EstimateTokenCount(collapsedContent);
            _logger?.LogInformation(
                "上下文折叠完成: 策略={Strategy}, 折叠段数={Collapsed}, 保留段数={Preserved}, 压缩比={Ratio:P}",
                options.Strategy, eligibleSegments.Count, segments.Count - eligibleSegments.Count,
                (double)collapsedTokenCount / originalTokenCount);
            return new ContextCollapseResult {
                Collapsed = true,
                CollapsedContent = collapsedContent,
                OriginalTokenCount = originalTokenCount,
                CollapsedTokenCount = collapsedTokenCount,
                SegmentsCollapsed = eligibleSegments.Count,
                SegmentsPreserved = segments.Count - eligibleSegments.Count,
                Strategy = options.Strategy,
                CollapsedSegments = collapsedSegmentInfos
            };
        } catch (Exception ex) {
            _logger?.LogError(ex, "上下文折叠失败");
            return BuildFailedResult(content, options, ex);
        }
    }

    private static ContextCollapseResult BuildUncollapsedResult(
        string content, int originalTokenCount, int preservedCount, ContextCollapseOptions options) {
        return new ContextCollapseResult {
            Collapsed = false,
            CollapsedContent = content,
            OriginalTokenCount = originalTokenCount,
            CollapsedTokenCount = originalTokenCount,
            SegmentsCollapsed = 0,
            SegmentsPreserved = preservedCount,
            Strategy = options.Strategy
        };
    }

    private static ContextCollapseResult BuildFailedResult(string content, ContextCollapseOptions options, Exception ex) {
        var tokenCount = EstimateTokenCount(content);
        return new ContextCollapseResult {
            Collapsed = false,
            CollapsedContent = content,
            OriginalTokenCount = tokenCount,
            CollapsedTokenCount = tokenCount,
            SegmentsCollapsed = 0,
            SegmentsPreserved = 0,
            Strategy = options.Strategy,
            ErrorMessage = ex.Message
        };
    }

    private async Task<(string Content, List<CollapsedSegmentInfo> Infos)> CollapseEligibleSegmentsAsync(
        string content, List<CollapsibleSegment> eligibleSegments, ContextCollapseOptions options, CancellationToken cancellationToken) {
        var collapsedContent = content;
        var collapsedSegmentInfos = new List<CollapsedSegmentInfo>();
        foreach (var segment in eligibleSegments) {
            var summary = await GenerateSummaryAsync(segment, options, cancellationToken).ConfigureAwait(false);
            var summaryTokenCount = EstimateTokenCount(summary);
            collapsedContent = ReplaceSegment(collapsedContent, segment.Content, summary);
            var preservedRefs = options.PreserveKeyReferences ? segment.KeyReferences : Array.Empty<string>();
            collapsedSegmentInfos.Add(new CollapsedSegmentInfo {
                SegmentId = SegmentId.From(segment.Id),
                Type = segment.Type,
                OriginalTokenCount = segment.TokenCount,
                SummaryTokenCount = summaryTokenCount,
                Summary = summary,
                PreservedReferences = preservedRefs
            });
        }
        return (collapsedContent, collapsedSegmentInfos);
    }

    /// <summary>
    /// 识别内容中所有可折叠的段
    /// </summary>
    /// <param name="content">原始内容</param>
    /// <param name="options">折叠选项，为 null 时使用平衡策略</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>可折叠段列表，按起始偏移升序排列</returns>
    public async Task<IReadOnlyList<CollapsibleSegment>> IdentifyCollapsibleSegmentsAsync(
        string content,
        ContextCollapseOptions? options = null,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(content);
        options ??= ContextCollapseOptions.Balanced;

        await Task.CompletedTask.ConfigureAwait(false);

        var segments = new List<CollapsibleSegment>();
        var segmentId = 0;

        CollectCodeBlockSegments(content, options, segments, ref segmentId);
        CollectRepetitiveSegments(content, options, segments, ref segmentId);
        CollectToolOutputSegments(content, options, segments, ref segmentId);

        return segments.OrderBy(s => s.StartOffset).ToList();
    }

    private void CollectCodeBlockSegments(string content, ContextCollapseOptions options, List<CollapsibleSegment> segments, ref int segmentId) {
        foreach (var (start, end) in ExtractCodeBlockRanges(content)) {
            var blockContent = content[start..end];
            var tokenCount = EstimateTokenCount(blockContent);
            if (tokenCount < options.MinSegmentTokenCount)
                continue;
            segments.Add(new CollapsibleSegment {
                Id = $"seg_{++segmentId}",
                Content = blockContent,
                Type = CollapsibleSegmentType.CodeBlock,
                StartOffset = start,
                EndOffset = end,
                TokenCount = tokenCount,
                CollapsePriority = CalculateCodeBlockPriority(blockContent, tokenCount, options.Strategy),
                KeyReferences = ExtractKeyReferences(blockContent)
            });
        }
    }

    private void CollectRepetitiveSegments(string content, ContextCollapseOptions options, List<CollapsibleSegment> segments, ref int segmentId) {
        foreach (var pattern in DetectRepetitivePatterns(content)) {
            var tokenCount = EstimateTokenCount(pattern.Content);
            if (tokenCount < options.MinSegmentTokenCount)
                continue;
            segments.Add(new CollapsibleSegment {
                Id = $"seg_{++segmentId}",
                Content = pattern.Content,
                Type = CollapsibleSegmentType.RepetitivePattern,
                StartOffset = pattern.StartOffset,
                EndOffset = pattern.EndOffset,
                TokenCount = tokenCount,
                CollapsePriority = CalculateRepetitivePriority(tokenCount, pattern.RepetitionCount, options.Strategy),
                KeyReferences = Array.Empty<string>()
            });
        }
    }

    private void CollectToolOutputSegments(string content, ContextCollapseOptions options, List<CollapsibleSegment> segments, ref int segmentId) {
        foreach (var (start, end) in ExtractToolOutputRanges(content)) {
            var blockContent = content[start..end];
            var tokenCount = EstimateTokenCount(blockContent);
            if (tokenCount < options.MinSegmentTokenCount)
                continue;
            segments.Add(new CollapsibleSegment {
                Id = $"seg_{++segmentId}",
                Content = blockContent,
                Type = CollapsibleSegmentType.ToolOutput,
                StartOffset = start,
                EndOffset = end,
                TokenCount = tokenCount,
                CollapsePriority = CalculateToolOutputPriority(tokenCount, options.Strategy),
                KeyReferences = ExtractKeyReferences(blockContent)
            });
        }
    }

    /// <summary>
    /// 为指定段生成摘要
    /// </summary>
    /// <param name="segment">待生成摘要的可折叠段</param>
    /// <param name="options">折叠选项，为 null 时使用平衡策略</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>段摘要文本</returns>
    public async Task<string> GenerateSummaryAsync(
        CollapsibleSegment segment,
        ContextCollapseOptions? options = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(segment);
        options ??= ContextCollapseOptions.Balanced;

        await Task.CompletedTask.ConfigureAwait(false);

        var maxLen = options.MaxSummaryLength;
        var summary = segment.Type switch {
            CollapsibleSegmentType.CodeBlock => GenerateCodeBlockSummary(segment, maxLen),
            CollapsibleSegmentType.RepetitivePattern => GenerateRepetitiveSummary(segment, maxLen),
            CollapsibleSegmentType.ToolOutput => GenerateToolOutputSummary(segment, maxLen),
            CollapsibleSegmentType.HistoricalDialogue => GenerateDialogueSummary(segment, maxLen),
            CollapsibleSegmentType.LongProse => GenerateProseSummary(segment, maxLen),
            CollapsibleSegmentType.SystemMessage => segment.Content.Length > maxLen
                ? segment.Content[..maxLen] + "..."
                : segment.Content,
            _ => segment.Content.Length > maxLen ? segment.Content[..maxLen] + "..." : segment.Content
        };

        return summary;
    }

    private static string GenerateCodeBlockSummary(CollapsibleSegment segment, int maxLen) {
        var contentSpan = segment.Content.AsSpan();
        var ranges = LineSpanIndexer.BuildLineRanges(contentSpan);
        var firstLine = "";
        foreach (var (start, length) in ranges) {
            var lineSpan = contentSpan.Slice(start, length);
            if (!lineSpan.IsWhiteSpace()) {
                firstLine = lineSpan.ToString();
                break;
            }
        }
        var refs = segment.KeyReferences.Count > 0
            ? $" | Refs: {string.Join(", ", segment.KeyReferences.Take(5))}"
            : "";
        var summary = $"[Code: {ranges.Count} lines{refs}] {StringTruncator.Truncate(firstLine.Trim(), maxLen - 50)}";
        return StringTruncator.Truncate(summary, maxLen);
    }

    private static string GenerateRepetitiveSummary(CollapsibleSegment segment, int maxLen) {
        var contentSpan = segment.Content.AsSpan();
        var ranges = LineSpanIndexer.BuildLineRanges(contentSpan);
        var sample = "";
        var nonEmptyCount = 0;
        foreach (var (start, length) in ranges) {
            if (length == 0) continue;
            nonEmptyCount++;
            if (sample.Length == 0)
                sample = contentSpan.Slice(start, length).ToString();
        }
        var summary = $"[Repetitive pattern: {nonEmptyCount} lines] {StringTruncator.Truncate(sample.Trim(), maxLen - 60)}";
        return StringTruncator.Truncate(summary, maxLen);
    }

    private static string GenerateToolOutputSummary(CollapsibleSegment segment, int maxLen) {
        var refs = segment.KeyReferences.Count > 0
            ? $" | Refs: {string.Join(", ", segment.KeyReferences.Take(3))}"
            : "";
        var summary = $"[Tool output: ~{segment.TokenCount} tokens{refs}]";
        return StringTruncator.Truncate(summary, maxLen);
    }

    private static string GenerateDialogueSummary(CollapsibleSegment segment, int maxLen) {
        var lines = segment.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var summary = $"[Historical dialogue: {lines.Length} messages]";
        return StringTruncator.Truncate(summary, maxLen);
    }

    private static string GenerateProseSummary(CollapsibleSegment segment, int maxLen) {
        var content = segment.Content.Replace('\n', ' ').Trim();
        if (content.Length <= maxLen) {
            return content;
        }

        var truncateAt = content.LastIndexOf(' ', maxLen - 3);
        if (truncateAt <= 0) {
            truncateAt = maxLen - 3;
        }

        return content[..truncateAt] + "...";
    }

    private static int EstimateTokenCount(string content) {
        return (int)Math.Ceiling(content.Length / 4.0);
    }

    private static double CalculateCodeBlockPriority(string content, int tokenCount, CollapseStrategy strategy) {
        var basePriority = strategy switch {
            CollapseStrategy.Aggressive => 0.7,
            CollapseStrategy.Conservative => 0.3,
            _ => 0.5
        };

        var lengthBonus = Math.Min(0.2, tokenCount / 5000.0);
        var hasManyLines = LineSpanIndexer.BuildLineRanges(content.AsSpan()).Count > 50 ? 0.1 : 0;

        return Math.Min(1.0, basePriority + lengthBonus + hasManyLines);
    }

    private static double CalculateRepetitivePriority(int tokenCount, int repetitionCount, CollapseStrategy strategy) {
        var basePriority = strategy switch {
            CollapseStrategy.Aggressive => 0.8,
            CollapseStrategy.Conservative => 0.4,
            _ => 0.6
        };

        var repetitionBonus = Math.Min(0.15, repetitionCount * 0.03);
        return Math.Min(1.0, basePriority + repetitionBonus);
    }

    private static double CalculateToolOutputPriority(int tokenCount, CollapseStrategy strategy) {
        return strategy switch {
            CollapseStrategy.Aggressive => 0.9,
            CollapseStrategy.Conservative => 0.5,
            _ => 0.7
        };
    }

    private static List<(int Start, int End)> ExtractCodeBlockRanges(string content) {
        var ranges = new List<(int, int)>();
        var index = 0;

        while (index < content.Length) {
            var start = content.IndexOf("```", index, StringComparison.Ordinal);
            if (start < 0) break;

            var end = content.IndexOf("```", start + 3, StringComparison.Ordinal);
            if (end < 0) break;

            ranges.Add((start, end + 3));
            index = end + 3;
        }

        return ranges;
    }

    private static List<PatternRange> DetectRepetitivePatterns(string content) {
        var patterns = new List<PatternRange>();
        var contentSpan = content.AsSpan();
        var ranges = LineSpanIndexer.BuildLineRanges(contentSpan);
        var lineCounts = new Dictionary<string, (int Count, int FirstLine, int LastLine)>();

        for (var i = 0; i < ranges.Count; i++) {
            var (start, length) = ranges[i];
            var trimmed = contentSpan.Slice(start, length).Trim();
            if (trimmed.Length < 10) continue;

            var key = new string(trimmed.Length > 50 ? trimmed[..50] : trimmed);
            if (lineCounts.TryGetValue(key, out var existing)) {
                lineCounts[key] = (existing.Count + 1, existing.FirstLine, i);
            } else {
                lineCounts[key] = (1, i, i);
            }
        }

        foreach (var kvp in lineCounts) {
            if (kvp.Value.Count < 3) continue;

            var firstLine = kvp.Value.FirstLine;
            var lastLine = kvp.Value.LastLine;
            var startOffset = GetOffsetForLine(content, firstLine);
            var endOffset = GetOffsetForLine(content, lastLine) + ranges[lastLine].Length;

            if (endOffset > startOffset) {
                patterns.Add(new PatternRange {
                    Content = content[startOffset..Math.Min(endOffset, content.Length)],
                    StartOffset = startOffset,
                    EndOffset = Math.Min(endOffset, content.Length),
                    RepetitionCount = kvp.Value.Count
                });
            }
        }

        return patterns;
    }

    private static List<(int Start, int End)> ExtractToolOutputRanges(string content) {
        var ranges = new List<(int, int)>();
        var index = 0;

        while (index < content.Length) {
            var start = content.IndexOf("<tool_result>", index, StringComparison.Ordinal);
            if (start < 0) {
                start = content.IndexOf("<tool-output>", index, StringComparison.Ordinal);
            }
            if (start < 0) break;

            var endTag = "</tool_result>";
            var end = content.IndexOf(endTag, start, StringComparison.Ordinal);
            if (end < 0) {
                endTag = "</tool-output>";
                end = content.IndexOf(endTag, start, StringComparison.Ordinal);
            }
            if (end < 0) break;

            ranges.Add((start, end + endTag.Length));
            index = end + endTag.Length;
        }

        return ranges;
    }

    private static readonly Regex[] KeyReferencePatterns =
    [
        new(@"class\s+(\w+)"),
        new(@"interface\s+I(\w+)"),
        new(@"(\w+)\s*\("),
        new(@"using\s+([\w.]+)"),
        new(@"namespace\s+([\w.]+)"),
    ];

    private static IReadOnlyList<string> ExtractKeyReferences(string content) {
        var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var regex in KeyReferencePatterns) {
            var matches = regex.Matches(content);
            foreach (Match match in matches) {
                if (match.Groups.Count > 1) {
                    refs.Add(match.Groups[1].Value);
                }
            }
        }

        return refs.Take(10).ToList();
    }

    private static string ReplaceSegment(string content, string segment, string replacement) {
        var index = content.IndexOf(segment, StringComparison.Ordinal);
        if (index < 0) return content;

        return string.Concat(content.AsSpan(0, index), replacement, content.AsSpan(index + segment.Length));
    }

    private static int GetOffsetForLine(string content, int lineIndex) {
        var offset = 0;
        for (var i = 0; i < lineIndex && offset < content.Length; i++) {
            offset = content.IndexOf('\n', offset) + 1;
            if (offset <= 0) return content.Length;
        }
        return offset;
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public override void Dispose() {
        base.Dispose();
    }

    private sealed class PatternRange {
        /// <summary>获取重复模式内容。</summary>
        public string Content { get; init; } = string.Empty;
        /// <summary>获取起始偏移量。</summary>
        public int StartOffset { get; init; }
        /// <summary>获取结束偏移量。</summary>
        public int EndOffset { get; init; }
        /// <summary>获取重复次数。</summary>
        public int RepetitionCount { get; init; }
    }
}