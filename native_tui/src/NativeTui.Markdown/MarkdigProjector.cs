namespace NativeTui.Markdown;

/// <summary>
/// Markdig 投影器（M7-4）— Markdig AST → NativeTui.Core 块模型（ADR 0140 卫星层：
/// Markdig 依赖隔离在本项目，Core 保持零依赖；DTO 主题/宽度无关，渲染决策全部后置到 Core 布局层）。
/// 投影只产出结构 + 行内样式 flags（标题级别样式由布局层施加）；
/// TASK418：删除线 ~~text~~ 由开关 Markdown.Strikethrough 控制（默认接通，关时维持旧「忽略 ~」逐字节兼容）；
/// html 块/链接引用定义丢弃（基准 def/del/html 不渲染）；
/// 链接 mailto 降级纯文本、图片显示 URL（基准 formatToken link/image）。
/// </summary>
public static class MarkdigProjector
{
    /// <summary>解析管线 — UseAdvancedExtensions（表格/自动链接等 GFM 扩展，对齐青蛙TUI 先例）。</summary>
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

    /// <summary>TASK418 — 删除线 ~~text~~ 投影开关（TuiParam <c>Markdown.Strikethrough</c>，默认 1；读取属性非缓存，环境变量覆盖即时生效）。</summary>
    private static bool StrikethroughEnabled => NativeTui.Core.TuiParams.GetInt("Markdown.Strikethrough") == 1;

    /// <summary>
    /// 快路径投影 — 无 Markdown 语法字符返回 null（纯文本降级渲染），有则投影文档
    ///（对齐基准 hasMarkdownSyntax：前 500 字符采样检查，短回复跳过 ~3ms 解析成本）。
    /// </summary>
    public static MarkdownDocument? ProjectOptional(string text) =>
        HasMarkdownSyntax(text) ? Project(text) : null;

    /// <summary>Markdown 源文本 → Core 块模型文档。</summary>
    public static MarkdownDocument Project(string markdown) =>
        new(ProjectBlocks(Markdig.Markdown.Parse(markdown, Pipeline)));

    /// <summary>已解析 Markdig 文档 → Core 块模型投影（internal — 流式投影器共享同一分派，零重复）。</summary>
    internal static IReadOnlyList<MarkdownBlock> ProjectBlocks(Markdig.Syntax.MarkdownDocument document) =>
        document.Select(ProjectBlock).OfType<MarkdownBlock>().ToList();

    /// <summary>共享解析管线（internal — 流式投影器块边界探测复用，UseAdvancedExtensions 一致解析语义）。</summary>
    internal static MarkdownPipeline SharedPipeline => Pipeline;

    /// <summary>
    /// Markdown 语法标记检测（internal — 流式投影器无语法快路径共享；基准 MD_SYNTAX_RE 移植：
    /// 任意位置语法字符 / 空行 / 行首有序列表，采样前 500 字符）。
    /// </summary>
    internal static bool HasMarkdownSyntax(string text)
    {
        var sample = text.Length > 500 ? text.AsSpan(0, 500) : text.AsSpan();
        foreach (var current in sample)
        {
            if (current is '#' or '*' or '`' or '[' or '|' or '>' or '~' or '-' or '_')
            {
                return true;
            }
        }

        if (sample.IndexOf("http://", StringComparison.OrdinalIgnoreCase) >= 0
            || sample.IndexOf("https://", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        if (sample.IndexOf("\n\n".AsSpan(), StringComparison.Ordinal) >= 0)
        {
            return true;
        }

        var lineStart = 0;
        for (var index = 0; index <= sample.Length; index++)
        {
            if (index < sample.Length && sample[index] != '\n')
            {
                continue;
            }

            if (HasOrderedPrefix(sample[lineStart..index]))
            {
                return true;
            }

            lineStart = index + 1;
        }

        return false;
    }

    /// <summary>行首有序列表前缀 "N. " 检测。</summary>
    private static bool HasOrderedPrefix(ReadOnlySpan<char> line)
    {
        var digits = 0;
        while (digits < line.Length && char.IsDigit(line[digits]))
        {
            digits++;
        }

        return digits > 0 && digits + 1 < line.Length && line[digits] == '.' && line[digits + 1] == ' ';
    }

    /// <summary>块投影分派 — 未覆盖的块类型丢弃（返回 null）。</summary>
    private static MarkdownBlock? ProjectBlock(Block block) => block switch
    {
        HeadingBlock heading => new MarkdownHeading(heading.Level, ProjectInlines(heading.Inline, MarkdownStyle.None)),
        ParagraphBlock paragraph => new MarkdownParagraph(ProjectInlines(paragraph.Inline, MarkdownStyle.None)),
        FencedCodeBlock code => new MarkdownCode(code.Info ?? string.Empty, code.Lines.ToString()),
        CodeBlock code => new MarkdownCode(string.Empty, code.Lines.ToString()),
        QuoteBlock quote => new MarkdownQuote(quote.Select(ProjectBlock).OfType<MarkdownBlock>().ToList()),
        ListBlock list => ProjectList(list),
        ThematicBreakBlock => new MarkdownRule(),
        Table table => ProjectTable(table),
        _ => null,
    };

    /// <summary>列表投影 — 有序列表保留首项 Order 为 Start（基准 token.start）；TASK418 逐项识别任务列表勾选态。</summary>
    private static MarkdownBlock ProjectList(ListBlock list)
    {
        var items = list.OfType<ListItemBlock>().Select(ProjectListItem).ToList();
        return new MarkdownList(list.IsOrdered, OrderedStart(list), items);
    }

    /// <summary>任务列表项投影 — 子块序列通用投影；勾选态取自 Markdig TaskList 内联，未识别再回退原文前缀判断进行中。</summary>
    private static MarkdownListItem ProjectListItem(ListItemBlock item)
    {
        IReadOnlyList<MarkdownBlock> children = item.Select(ProjectBlock).OfType<MarkdownBlock>().ToList();
        var state = DetectTaskState(item);
        if (state.Checked is not null)
        {
            children = TrimTaskLeadingSpace(children);
        }
        else if (state.InProgress)
        {
            children = StripInProgressMarker(children);
        }

        return new MarkdownListItem(children, state.Checked, state.InProgress);
    }

    /// <summary>有序列表起始编号（首个 Order&gt;0 的项；无序或缺失回退 1）。</summary>
    private static int OrderedStart(ListBlock list) =>
        list.OfType<ListItemBlock>().FirstOrDefault(static item => item.Order > 0)?.Order ?? 1;

    /// <summary>识别任务列表状态：Markdig TaskList 内联给出 Checked；未识别时回退原文开头 `[>]`/`[~]` 判进行中。</summary>
    private static (bool? Checked, bool InProgress) DetectTaskState(ListItemBlock item)
    {
        foreach (var leaf in item.OfType<LeafBlock>())
        {
            var task = FindTaskList(leaf.Inline);
            if (task is not null)
            {
                return (task.Checked, false);
            }
        }

        var leading = LeadingPlainText(item);
        if (leading.StartsWith("[>]", StringComparison.Ordinal) || leading.StartsWith("[~]", StringComparison.Ordinal))
        {
            return (null, true);
        }

        return (null, false);
    }

    /// <summary>在行内子树中查找 Markdig 任务列表内联（容器递归，首个命中返回）。</summary>
    private static Markdig.Extensions.TaskLists.TaskList? FindTaskList(ContainerInline? container)
    {
        if (container is null)
        {
            return null;
        }

        var current = container.FirstChild;
        while (current is not null)
        {
            if (current is Markdig.Extensions.TaskLists.TaskList task)
            {
                return task;
            }

            if (current is ContainerInline nested)
            {
                var inner = FindTaskList(nested);
                if (inner is not null)
                {
                    return inner;
                }
            }

            current = current.NextSibling;
        }

        return null;
    }

    /// <summary>拼接首叶子块开头的纯文本（字面量/代码段），用于进行中标记回退判断。</summary>
    private static string LeadingPlainText(ListItemBlock item)
    {
        var leaf = item.OfType<LeafBlock>().FirstOrDefault();
        if (leaf?.Inline is null)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        var current = leaf.Inline.FirstChild;
        while (current is not null)
        {
            if (current is LiteralInline literal)
            {
                builder.Append(literal.Content.ToString());
            }
            else if (current is CodeInline code)
            {
                builder.Append(code.Content.ToString());
            }
            else
            {
                break;
            }

            current = current.NextSibling;
        }

        return builder.ToString();
    }

    /// <summary>Markdig 任务列表内联只消费 `[ ]`/`[x]` 标记本身，其后一个前导空格仍留在正文首段 —
    /// 复选框前缀渲染前剥除该空格，避免「☐  a」双空格（TASK418）。</summary>
    private static IReadOnlyList<MarkdownBlock> TrimTaskLeadingSpace(IReadOnlyList<MarkdownBlock> children)
    {
        if (children.Count == 0 || children[0] is not MarkdownParagraph paragraph || paragraph.Segments.Count == 0)
        {
            return children;
        }

        var segments = paragraph.Segments.ToList();
        var first = segments[0];
        if (!first.Text.StartsWith(' '))
        {
            return children;
        }

        var trimmed = first.Text[1..];
        if (trimmed.Length == 0)
        {
            segments.RemoveAt(0);
        }
        else
        {
            segments[0] = first with { Text = trimmed };
        }

        return [new MarkdownParagraph(segments), .. children.Skip(1)];
    }

    /// <summary>进行中标记回退分支：从首段落段序列剥除开头的 `[>]`/`[~]` 标记（含紧随空格），避免前缀与标记重复。</summary>
    private static IReadOnlyList<MarkdownBlock> StripInProgressMarker(IReadOnlyList<MarkdownBlock> children)
    {
        if (children.Count == 0 || children[0] is not MarkdownParagraph paragraph)
        {
            return children;
        }

        var segments = paragraph.Segments.ToList();
        if (!TryConsumeMarker(segments, "[>]") && !TryConsumeMarker(segments, "[~]"))
        {
            return children;
        }

        return [new MarkdownParagraph(segments), .. children.Skip(1)];
    }

    /// <summary>从段序列开头消费指定任务标记：首段须为纯文本且以标记开头；剥除标记与紧随的一个空格。</summary>
    private static bool TryConsumeMarker(List<MarkdownSegment> segments, string marker)
    {
        if (segments.Count == 0)
        {
            return false;
        }

        var first = segments[0];
        if (first.Style != MarkdownStyle.None || !first.Text.StartsWith(marker, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = first.Text[marker.Length..];
        if (rest.StartsWith(' '))
        {
            rest = rest[1..];
        }

        if (rest.Length == 0)
        {
            segments.RemoveAt(0);
        }
        else
        {
            segments[0] = first with { Text = rest };
        }

        return true;
    }

    /// <summary>表格投影 — IsHeader 行为表头，其余为数据行（Markdig TableRow.IsHeader）；
    /// 列对齐取分隔行语义（TASK069-M4 — `:--` 左 / `:-:` 中 / `--:` 右）。</summary>
    private static MarkdownBlock ProjectTable(Table table)
    {
        var rows = table.OfType<TableRow>().ToList();
        var headers = rows.Where(static row => row.IsHeader).Select(ProjectRow).FirstOrDefault() ?? [];
        var data = rows.Where(static row => !row.IsHeader).Select(ProjectRow).ToList();
        var aligns = table.ColumnDefinitions
            .Select(static column => column.Alignment switch
            {
                TableColumnAlign.Left => MarkdownTableAlign.Left,
                TableColumnAlign.Center => MarkdownTableAlign.Center,
                TableColumnAlign.Right => MarkdownTableAlign.Right,
                _ => MarkdownTableAlign.None,
            })
            .ToList();
        return new MarkdownTable(headers, data, aligns);
    }

    /// <summary>表格行投影 — 行 → 格列表（每格 = 其内 leaf 块行内段的顺序拼接，对齐青蛙TUI CellText 拼接先例）。</summary>
    private static IReadOnlyList<IReadOnlyList<MarkdownSegment>> ProjectRow(TableRow row) =>
        row.OfType<TableCell>()
            .Select(cell => ProjectInlines(cell.OfType<LeafBlock>().SelectMany(static leaf => EnumerateInlines(leaf.Inline)), MarkdownStyle.None))
            .ToList();

    /// <summary>行内投影 — 序列递归 + 样式 flags 叠加（基准 inherited 语义；ContainerInline 即 IEnumerable&lt;Inline&gt;）。</summary>
    private static IReadOnlyList<MarkdownSegment> ProjectInlines(IEnumerable<Inline>? inlines, MarkdownStyle inherited)
    {
        var segments = new List<MarkdownSegment>();
        foreach (var inline in inlines ?? [])
        {
            ProjectInline(inline, inherited, segments);
        }

        return segments;
    }

    /// <summary>行内分派投影（各分支独立成方法）。</summary>
    private static void ProjectInline(Inline inline, MarkdownStyle inherited, List<MarkdownSegment> segments)
    {
        switch (inline)
        {
            case LiteralInline literal:
                AppendLiteral(segments, literal, inherited);
                break;
            case CodeInline code:
                segments.Add(new MarkdownSegment(code.Content, inherited | MarkdownStyle.Code));
                break;
            case EmphasisInline emphasis:
                ProjectEmphasis(emphasis, inherited, segments);
                break;
            case LinkInline link:
                ProjectLink(link, inherited, segments);
                break;
            case AutolinkInline autolink:
                segments.Add(new MarkdownSegment(autolink.Url, MarkdownStyle.Link, autolink.Url));
                break;
            case LineBreakInline:
                // TASK107 — 段内换行投影为 "\n" 段（MarkdownLayout 已支持段内硬换行）。
                // 旧版直接丢弃：`> 第一行\n> 第二行` 两行被拼成 "引用块第一行引用块第二行"；
                // 基准 marked 的软换行同样保留换行（formatToken 的 br/EOL 语义）。
                segments.Add(new MarkdownSegment("\n", inherited));
                break;
            case ContainerInline nested:
                ProjectInlinesInto(nested, inherited, segments);
                break;
            case Markdig.Extensions.TaskLists.TaskList:
                // TASK418 — 任务列表勾选态由 MarkdownListItem.Checked 承载，行内 TaskList 标记不投影为文本
                //（否则 default 分支会把类型全名 "Markdig.Extensions.TaskLists.TaskList" 写成正文）。
                break;
            default:
                if (inline.ToString() is { Length: > 0 } fallback)
                {
                    segments.Add(new MarkdownSegment(fallback, inherited));
                }

                break;
        }
    }

    /// <summary>强调投影 — DelimiterCount>=2 为粗体、单个为斜体；'~' 双波浪在删除线开关接通时投影 Strikethrough，其余保持旧忽略语义。</summary>
    private static void ProjectEmphasis(EmphasisInline emphasis, MarkdownStyle inherited, List<MarkdownSegment> segments)
    {
        if (emphasis.DelimiterChar == '~')
        {
            var strike = StrikethroughEnabled && emphasis.DelimiterCount >= 2;
            ProjectInlinesInto(emphasis, strike ? inherited | MarkdownStyle.Strikethrough : inherited, segments);
            return;
        }

        var style = inherited | (emphasis.DelimiterCount >= 2 ? MarkdownStyle.Bold : MarkdownStyle.Italic);
        ProjectInlinesInto(emphasis, style, segments);
    }

    /// <summary>链接投影 — 图片显示 URL / mailto 降级纯文本 / 其余显示文本携带 Link 标签
    /// + Url 载体（DSG043 P1：递归完成后子段区间回填 Url — 链接内嵌套强调时每子段独立携带
    /// 同一 Url，布局层折行拆分后区间仍可溯源；OSC 8 渲染注入后续批次消费）。</summary>
    private static void ProjectLink(LinkInline link, MarkdownStyle inherited, List<MarkdownSegment> segments)
    {
        if (link.IsImage)
        {
            segments.Add(new MarkdownSegment(link.Url ?? string.Empty, MarkdownStyle.None));
            return;
        }

        if (link.Url?.StartsWith("mailto:", StringComparison.Ordinal) == true)
        {
            ProjectInlinesInto(link, MarkdownStyle.None, segments);
            return;
        }

        var start = segments.Count;
        ProjectInlinesInto(link, inherited | MarkdownStyle.Link, segments);
        var url = link.Url;
        if (url is { Length: > 0 })
        {
            for (var i = start; i < segments.Count; i++)
            {
                if (segments[i].Style.HasFlag(MarkdownStyle.Link))
                {
                    segments[i] = segments[i] with { Url = url };
                }
            }
        }
    }

    /// <summary>容器行内递归投影（共享目标段列表）。</summary>
    private static void ProjectInlinesInto(ContainerInline container, MarkdownStyle inherited, List<MarkdownSegment> segments)
    {
        foreach (var inline in container)
        {
            ProjectInline(inline, inherited, segments);
        }
    }

    /// <summary>字面量段 — 与前段同样式时合并（消除碎片段）。</summary>
    private static void AppendLiteral(List<MarkdownSegment> segments, LiteralInline literal, MarkdownStyle inherited)
    {
        var text = literal.Content.ToString();
        if (text.Length == 0)
        {
            return;
        }

        if (segments.Count > 0 && segments[^1].Style == inherited)
        {
            segments[^1] = segments[^1] with { Text = segments[^1].Text + text };
            return;
        }

        segments.Add(new MarkdownSegment(text, inherited));
    }

    /// <summary>容器展开为行内序列（表格单元格多 leaf 块拼接用）。</summary>
    private static IEnumerable<Inline> EnumerateInlines(ContainerInline? container)
    {
        if (container is null)
        {
            yield break;
        }

        foreach (var inline in container)
        {
            yield return inline;
        }
    }
}
