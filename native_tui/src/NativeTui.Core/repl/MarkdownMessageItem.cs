namespace NativeTui.Core.Repl;

/// <summary>
/// Markdown 消息项（M7-4/M7-5）— 对齐基准 AssistantTextMessage：
/// ● 圆点占 col0（NoSelect minWidth 2，text 色），Markdown 各行从 col2 起（flex row 续行对齐）；
/// 物理行由 MarkdownLayout 按 width-2 缓存布局（宽度变化才重算；高亮随布局一次性算好缓存）；
/// 段样式经 MessageRenderer.MapMarkdownStyle 映射（Code → permission 色，对齐基准 codespan）；
/// 代码行高亮在段写完后按色段覆写前景（M7-5 — 高亮器由宿主注入，null = 降级纯文本）。
/// TASK062 结构化：存在 CoT 内容或思考时长 &gt; 0 时正文上方 dim 思考摘要行 + Ctrl+O 展开 CoT（同 AssistantMessageItem 语义）。
/// </summary>
public sealed class MarkdownMessageItem(MarkdownDocument document, ICodeHighlighter? highlighter = null, int thinkingDurationMs = 0, string? thinkingContent = null, int messageId = 0, bool thinkingRedacted = false, string? workspaceRoot = null) : IScrollItem, ICursorNavigable, ITextMatchable
{
    /// <summary>思考内容行数上限守卫（超限折叠截断提示 — CoT 刷屏防护）。</summary>
    private static readonly int MaxThinkingLines = TuiParams.GetInt("MarkdownMessageItem.MaxThinkingLines"); // yaml默认 200

    /// <summary>Markdown 正文缩进列（● + 空格，对齐基准 NoSelect minWidth 2）。</summary>
    private static readonly int BodyIndentCols = TuiParams.GetInt("MarkdownMessageItem.BodyIndentCols"); // yaml默认 2

    /// <summary>块模型文档（暴露供宿主断言与演示构造）。</summary>
    public MarkdownDocument Document { get; } = document;

    /// <summary>思考总时长 ms（0 = 时长未知/快流回合，不单独决定是否渲染思考行）。</summary>
    public int ThinkingDurationMs => thinkingDurationMs;

    /// <summary>CoT 全文（null = 无内容不可展开）。</summary>
    public string? ThinkingContent => thinkingContent;

    /// <summary>思考被服务端脱敏（TASK069 #18 — transcript/verbose 投影 "✻ Thinking…" 存根）。</summary>
    public bool ThinkingRedacted => thinkingRedacted;

    /// <summary>消息序号（会话级 — Ctrl+O 定位/transcript 对账）。</summary>
    public int MessageId => messageId;

    /// <summary>命中标识 — 含思考摘要时支持鼠标左键点击原地展开/收起思考块。</summary>
    public string? HitTestId => HasThinkingSummary ? $"thinking:md:{messageId}" : null;

    /// <summary>思考块展开态（Ctrl+O 切换）。</summary>
    public bool IsThinkingExpanded { get; private set; }

    /// <summary>思考摘要行可见性 — 时长 &gt; 0（正常计时）或 CoT 全文非空（极快响应时长结算为 0ms 时
    /// 仍须给出可展开入口，否则思考块在默认视图整块消失、只能 ctrl+o 转录里找到）；脱敏思考不渲染。</summary>
    private bool HasThinkingSummary => !thinkingRedacted && (thinkingDurationMs > 0 || thinkingContent is { Length: > 0 });

    /// <summary>切换思考块展开态（有 CoT 才有效）。</summary>
    public void ToggleThinking() {
        if (thinkingContent is { Length: > 0 }) {
            IsThinkingExpanded = !IsThinkingExpanded;
        }
    }

    /// <summary>段落/标题文本 + CoT 匹配（transcript 搜索 — 块段拼接为可搜索纯文本）。</summary>
    public bool ContainsText(string query) {
        if (thinkingContent?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) {
            return true;
        }

        foreach (var block in Document.Blocks) {
            var segments = block switch {
                MarkdownParagraph paragraph => paragraph.Segments,
                MarkdownHeading heading => heading.Segments,
                _ => null,
            };
            if (segments is null) {
                continue;
            }

            foreach (var segment in segments) {
                if (segment.Text.Contains(query, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>内容高度 = margin 1 + 布局行数（空文档至少 1 行圆点行）+ 思考摘要行（有思考）+ CoT 行数（展开态）。</summary>
    public int MeasureHeight(int width) =>
        1 + Math.Max(1, LayoutFor(width).Lines.Count)
        + (HasThinkingSummary ? 1 : 0)
        + (IsThinkingExpanded ? CountThinkingLines() : 0);

    /// <summary>渲染：margin 行留空 → 思考摘要行（有思考且未脱敏）→ CoT（展开态）→ ● text 色（col0）→ 各物理行从 col2 起逐段写 → 代码行覆写高亮前景。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var row = frame.Y + 1;
        if (HasThinkingSummary)
        {
            MessageRenderer.RenderThinkingSummary(screen, frame with { Y = row++, Height = 1 }, theme, thinkingDurationMs, IsThinkingExpanded);
        }

        if (IsThinkingExpanded && thinkingContent is { Length: > 0 })
        {
            var lines = CountThinkingLines();
            MessageRenderer.RenderExpandedThinkingContent(screen, frame with { Y = row, Height = lines }, theme, TruncateThinking());
            row += lines;
        }

        var text = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text });
        screen.WriteText(row, frame.X, Figures.MessageBullet, text, frame.Right);
        var layout = LayoutFor(frame.Width);
        for (var index = 0; index < layout.Lines.Count; index++)
        {
            var lineFrame = frame with { Y = row + index, Height = 1 };
            MessageRenderer.RenderMarkdownLine(screen, lineFrame, theme, BodyIndentCols, layout.Lines[index]);
            if (layout.Highlights[index] is { } highlight)
            {
                MessageRenderer.ApplyCodeHighlight(screen, lineFrame.Y, frame.X + BodyIndentCols, highlight.Spans, frame.Right, theme.ExpandedBlockBackground);
            }

            // DSG043 P3 — 链接区间平移写入（布局行内容列 → Screen 物理列 + BodyIndent 偏移；
            // 同时识别行内代码中的工作区文件路径，生成 file:// 链接支持点击在外部编辑器打开）
            var rowLinks = CollectRowLinks(layout.Lines[index], layout.Links[index], frame.X + BodyIndentCols);
            if (rowLinks.Count > 0)
            {
                screen.SetLinks(lineFrame.Y, rowLinks);
            }
        }
    }

    private List<LinkSpan> CollectRowLinks(IReadOnlyList<MarkdownSegment> segments, IReadOnlyList<LinkSpan>? existing, int baseCol)
    {
        var result = new List<LinkSpan>();
        if (existing is { Count: > 0 })
        {
            for (var i = 0; i < existing.Count; i++)
            {
                var span = existing[i];
                result.Add(span with { StartCol = span.StartCol + baseCol, EndCol = span.EndCol + baseCol });
            }
        }

        if (string.IsNullOrWhiteSpace(workspaceRoot))
        {
            return result;
        }

        var col = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var width = StringWidth.Of(seg.Text);
            if (seg.Url is null
                && seg.Style.HasFlag(MarkdownStyle.Code)
                && WorkspaceFileLinkResolver.TryResolve(workspaceRoot, seg.Text, out var fullPath, out var line))
            {
                var uri = line is { } ln ? $"file://{fullPath}#L{ln}" : $"file://{fullPath}";
                result.Add(new LinkSpan(col + baseCol, col + width + baseCol, uri));
            }

            col += width;
        }

        return result;
    }

    /// <summary>CoT 展开行数（含超限截断行）。</summary>
    private int CountThinkingLines() => TruncateThinking().Split('\n').Length;

    /// <summary>CoT 截断守卫 — 超行数上限时截断并附提示行。</summary>
    private string TruncateThinking() {
        if (thinkingContent is not { Length: > 0 })
            return string.Empty;

        var lines = thinkingContent.Split('\n');
        return lines.Length > MaxThinkingLines
            ? string.Join("\n", lines[..MaxThinkingLines]) + $"\n… 思考内容超 {MaxThinkingLines} 行已截断"
            : thinkingContent;
    }

    /// <summary>按宽度取缓存布局（内容宽 = width - 2 缩进；高亮随布局缓存 — 宽度不变不重算）。</summary>
    private MarkdownLayoutResult LayoutFor(int width)
    {
        if (_layout is null || _layoutWidth != width)
        {
            _layout = MarkdownLayout.LayoutWithHighlights(Document, Math.Max(0, width - BodyIndentCols), highlighter);
            _layoutWidth = width;
        }

        return _layout;
    }

    /// <summary>缓存的布局宽度（-1 = 未布局）。</summary>
    private int _layoutWidth = -1;

    /// <summary>缓存的布局结果（行 + 逐行高亮）。</summary>
    private MarkdownLayoutResult? _layout;
}
