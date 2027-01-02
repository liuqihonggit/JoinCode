namespace NativeTui.Core.Repl;

/// <summary>
/// transcript 全屏渲染器（S6 收敛）— 消费 <see cref="TranscriptScreenData"/> 渲染整屏模态：
/// 行窗口 [ScrollOffset, ScrollOffset+ViewportHeight) 自屏顶逐行写入（超宽由 WriteText
/// rightBound 裁剪），屏底 1 行 transcript footer（起始列 max(gutter,2) 对齐 FooterBar 锚点）：
/// 搜索栏打开 = `/` + 查询 + 右对齐 `N/M` 徽章（TranscriptSearchBar 形态）；
/// 查询激活（栏关）= 标题+提示 · n/N 跳转 + 右对齐徽章；
/// 默认 = dim 标题+提示（TranscriptModeFooter 汉化文案）。
/// TASK422 留白：整屏内容收敛到主列左右留白 g = <see cref="TuiSpacing.EffectivePageGutterX(int)"/>
/// 内区（卡片底色/选区铺底只铺 g..Cols-g，两侧 gutter 不着色）；g=0 时逐字节回退旧全出血布局。
/// 纯静态渲染 — 状态唯一来源是 TranscriptController（经 ReplShell 每帧投影）。
/// <para>
/// TASK175 版式修复 — 此前整屏清一色默认前景，工具结果、CoT、错误块与正文挤成一片"白纸"。
/// 现在按 <see cref="TranscriptLineKind"/> 分区着色，与主屏视觉语言同构：
/// 用户消息＝用户底色卡片、工具结果＝展开块底色卡片、每轮注入＝注入上下文底色（与工具结果不同档，
/// 否则两万字提示词会把整屏染成一片）、错误块＝卡片+错误前景、
/// 补丁＝diff 红绿满行、CoT 与元信息＝dim 弱化；搜索命中用反色+粗体（不依赖主题色，深浅色终端都可读）。
/// 分区只靠底色/前景，不额外插入分隔行 —— transcript 行数必须保持"内容即行"，
/// 逐消息横线既会让行数近乎翻倍、也违背快照"不塞空行"的既有不变量；
/// 消息边界本来就有 ❯ / ● / ⎿ 前缀标识。
/// </para>
/// </summary>
public static class TranscriptRenderer
{
    /// <summary>footer 行行数（视口行数扣减依据 — 屏底恒 1 行）。</summary>
    public const int FooterRows = 1;

    /// <summary>footer 内容左起列锚点（paddingX=2 — 对齐 FooterBar 组装层 frame.X=2 先例；gutter 内缩不小于此值）。</summary>
    private const int FooterPaddingX = 2;

    /// <summary>当前帧生效的主列左右留白列数（窄屏退化由 <see cref="TuiSpacing.EffectivePageGutterX(int)"/> 负责；0 = 旧全出血布局，逐字节等价）。</summary>
    private static int GutterOf(Screen screen) => TuiSpacing.EffectivePageGutterX(screen.Cols);

    /// <summary>渲染整屏 transcript（首行提示 → 行窗口 → footer 行；屏高 ≥ 2）。</summary>
    public static void Render(Screen screen, Theme theme, TranscriptScreenData data)
    {
        RenderHeader(screen, theme);
        RenderLines(screen, theme, data);
        RenderFooter(screen, theme, data);
    }

    /// <summary>首行红色提示 — 告知用户可 ESC 或 ↑ 退出（右对齐补一条 dim 浏览提示，避免只看到红色警告）；
    /// 文案起点与右缘均收敛到主列留白内区（TASK422）。</summary>
    private static void RenderHeader(Screen screen, Theme theme)
    {
        var gutter = GutterOf(screen);
        var rightBound = screen.Cols - gutter;
        var errorStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Error });
        var col = screen.WriteText(0, gutter, "按 ESC 退出", errorStyle, rightBound);
        var hint = $"{Figures.MiddotSeparator}全文转录{Figures.MiddotSeparator}/ 搜索";
        var hintCol = rightBound - RuneWidth.OfText(hint);
        if (hintCol > col + 1)
        {
            var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true, Foreground = theme.Subtle });
            screen.WriteText(0, hintCol, hint, dim, rightBound);
        }
    }

    /// <summary>帧尾光标位（inline 模式 — ReplShell frameEnd 消费）：
    /// 搜索栏打开 = 查询文本尾（可感知插入点）；否则屏底行首（浏览态无编辑光标）。
    /// 列位对齐 footer 起始列 max(gutter, FooterPaddingX)；<see cref="TuiSpacing.EffectivePageGutterX(int)"/>
    /// 上限为 PageGutterX=2，故 max(gutter,2) 恒等于 FooterPaddingX=2，光标公式无需终端列数即可与 footer 对齐。</summary>
    public static CursorPos CursorPos(TranscriptScreenData data, int screenRows)
    {
        if (data.Footer.SearchQuery is { } query)
        {
            return new CursorPos(FooterPaddingX + 1 + RuneWidth.OfText(query), screenRows - 1);
        }

        return new CursorPos(0, screenRows - 1);
    }

    /// <summary>行窗口渲染 — 视口逐行按种类着色写冻结行（首行被提示占用，从 row 1 开始；
    /// 行索引超快照末尾即止；右缘裁剪走 rightBound）。命中索引在进入循环前按行聚合一次。</summary>
    private static void RenderLines(Screen screen, Theme theme, TranscriptScreenData data)
    {
        var matchesByLine = GroupMatchesByLine(data.Matches);
        var gutter = GutterOf(screen);
        var rightBound = screen.Cols - gutter;
        for (var viewRow = 0; viewRow < data.ViewportHeight && viewRow + 1 < screen.Rows - FooterRows; viewRow++)
        {
            var lineIndex = data.ScrollOffset + viewRow;
            if (lineIndex >= data.Lines.Count)
            {
                return;
            }

            RenderLine(
                screen,
                theme,
                viewRow + 1,
                lineIndex,
                data.Lines[lineIndex],
                data.KindAt(lineIndex),
                matchesByLine.GetValueOrDefault(lineIndex),
                data.Selection,
                gutter,
                rightBound);
        }
    }

    /// <summary>单行渲染 — 先判定种类底色并满行铺底，再写文本（文本样式自带同底色，
    /// 否则逐字写入会用"无底色"覆盖刚铺好的块，真机表现为块里透出黑条）。</summary>
    private static void RenderLine(
        Screen screen,
        Theme theme,
        int row,
        int lineIndex,
        string text,
        TranscriptLineKind kind,
        List<TranscriptMatch>? matches,
        TranscriptSelection? selection,
        int gutter,
        int rightBound)
    {
        var style = StyleFor(theme, kind);
        if (style.Background != Color.Default)
        {
            FillRow(screen, row, style.Background, gutter, rightBound);
        }

        var lineSelected = selection?.IsLineSelected(lineIndex) == true;
        var charSelection = selection?.GetCharSelectionOnLine(lineIndex, text.Length);
        if (text.Length == 0)
        {
            if (lineSelected)
            {
                FillSelectionRow(screen, row, gutter, rightBound);
            }
            return;
        }

        WriteWithMatches(screen, row, text, style, matches, lineSelected, charSelection, gutter, rightBound);
    }

    /// <summary>满行铺底（与主屏 RenderUser 灰底、diff 红绿条同构的"卡片"底板）；
    /// 底色只铺主列留白内区，两侧 gutter 不着色，形成左右呼吸（TASK422）。</summary>
    private static void FillRow(Screen screen, int row, Color background, int gutter, int rightBound)
    {
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = background });
        screen.WriteText(row, gutter, new string(' ', rightBound - gutter), fill, rightBound);
    }

    /// <summary>整行选区铺底（反色整行 — 不依赖主题色，深浅色终端都可读）；同样限制在留白内区。</summary>
    private static void FillSelectionRow(Screen screen, int row, int gutter, int rightBound)
    {
        var fill = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        screen.WriteText(row, gutter, new string(' ', rightBound - gutter), fill, rightBound);
    }

    /// <summary>行种类 → 文本样式（底色 + 前景 + 弱化）。工具结果与每轮注入共用展开块底色，
    /// 与主屏消息流内展开块的视觉语汇保持一致。</summary>
    private static TextStyle StyleFor(Theme theme, TranscriptLineKind kind) => kind switch
    {
        TranscriptLineKind.User => new TextStyle { Background = theme.UserMessageBackground },
        TranscriptLineKind.ToolResult => new TextStyle { Background = theme.ExpandedBlockBackground },
        TranscriptLineKind.Prompt => new TextStyle { Background = theme.PromptContextBackground },
        TranscriptLineKind.ToolError => new TextStyle
        {
            Background = theme.ExpandedBlockBackground,
            Foreground = theme.Error,
        },
        TranscriptLineKind.DiffAdded => new TextStyle { Background = theme.DiffAdded },
        TranscriptLineKind.DiffRemoved => new TextStyle { Background = theme.DiffRemoved },
        TranscriptLineKind.DiffContext => new TextStyle { Dim = true },
        TranscriptLineKind.Thinking => new TextStyle { Dim = true },
        // TASK181 D5 — 引擎注入块弱化：不给底色（不占工具结果卡片），只压暗前景，
        // 让"这段不是文件内容"一眼可辨（claude code 干脆不显示，这里保留可读但降噪）。
        TranscriptLineKind.Injection => new TextStyle { Dim = true },
        TranscriptLineKind.Meta => new TextStyle { Dim = true },
        _ => TextStyle.Default,
    };

    /// <summary>按命中区间切写一行 — 未命中段用行样式，命中段用反色+粗体（theme 无关，
    /// 深色/浅色终端都可读）；列号是字符索引（与搜索状态同一口径），写入位置由 WriteText 回传，
    /// CJK 双宽/跳过制表符都不会错位。</summary>
    private static void WriteWithMatches(
        Screen screen,
        int row,
        string text,
        TextStyle style,
        List<TranscriptMatch>? matches,
        bool lineSelected,
        (int Start, int EndExclusive)? charSelection,
        int gutter,
        int rightBound)
    {
        var baseId = screen.Styles.GetOrAdd(lineSelected ? style with { Inverse = true } : style);
        var charStart = charSelection?.Start ?? -1;
        var charEnd = charSelection?.EndExclusive ?? -1;
        if (matches is not { Count: > 0 } && charStart < 0)
        {
            screen.WriteText(row, gutter, text, baseId, rightBound);
            return;
        }

        var highlightId = screen.Styles.GetOrAdd(style with { Inverse = true, Bold = true });
        var selectionId = screen.Styles.GetOrAdd(style with { Inverse = true });
        var cursor = 0;
        var col = gutter;

        // 收集所有需要切段的位置：搜索命中段（搜索反色粗体优先）+ 字符选区段（仅反色）。
        var ranges = new List<(int Start, int Length, int StyleId)>();
        if (matches is { Count: > 0 })
        {
            foreach (var match in matches)
            {
                var start = Math.Clamp(match.Column, 0, text.Length);
                if (start >= text.Length)
                {
                    continue;
                }
                var length = Math.Clamp(match.Length, 0, text.Length - start);
                if (length > 0)
                {
                    ranges.Add((start, length, highlightId));
                }
            }
        }
        if (charStart >= 0 && charEnd > charStart)
        {
            var start = Math.Clamp(charStart, 0, text.Length);
            var end = Math.Clamp(charEnd, start, text.Length);
            if (end > start)
            {
                ranges.Add((start, end - start, selectionId));
            }
        }
        ranges.Sort(static (left, right) => left.Start.CompareTo(right.Start));

        foreach (var range in ranges)
        {
            var start = range.Start;
            if (start < cursor)
            {
                // 与上一段重叠：裁掉已写部分（搜索段在前时优先保留搜索高亮）。
                var cut = cursor - start;
                if (cut >= range.Length)
                {
                    continue;
                }
                start = cursor;
            }
            if (start > cursor)
            {
                col = screen.WriteText(row, col, text.AsSpan(cursor, start - cursor), baseId, rightBound);
            }
            var length = range.Length - (start - range.Start);
            col = screen.WriteText(row, col, text.AsSpan(start, length), range.StyleId, rightBound);
            cursor = start + length;
        }

        if (cursor < text.Length)
        {
            screen.WriteText(row, col, text.AsSpan(cursor), baseId, rightBound);
        }
    }

    /// <summary>命中按行聚合（行号 → 按列升序的命中序列）；空输入返回空字典，渲染零开销。</summary>
    private static Dictionary<int, List<TranscriptMatch>> GroupMatchesByLine(IReadOnlyList<TranscriptMatch>? matches)
    {
        var grouped = new Dictionary<int, List<TranscriptMatch>>();
        if (matches is not { Count: > 0 })
        {
            return grouped;
        }

        foreach (var match in matches)
        {
            if (!grouped.TryGetValue(match.LineIndex, out var list))
            {
                list = [];
                grouped[match.LineIndex] = list;
            }

            list.Add(match);
        }

        foreach (var list in grouped.Values)
        {
            list.Sort(static (left, right) => left.Column.CompareTo(right.Column));
        }

        return grouped;
    }

    /// <summary>footer 行渲染（屏底 1 行）— 搜索栏 / 查询激活带徽章 / 默认标题+提示 三形态；
    /// 起始列取 max(gutter, FooterPaddingX)，右缘锚点沿用既有 FooterPaddingX（TASK422）。</summary>
    private static void RenderFooter(Screen screen, Theme theme, TranscriptScreenData data)
    {
        var row = screen.Rows - FooterRows;
        var gutter = GutterOf(screen);
        var startCol = Math.Max(gutter, FooterPaddingX);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var right = screen.Cols - FooterPaddingX;
        if (data.Footer.SearchQuery is { } query)
        {
            // 搜索栏形态：`/` dim 前缀 + 查询默认色（编辑焦点可感知）+ 右对齐徽章
            var col = screen.WriteText(row, startCol, "/", dim, right);
            if (query.Length > 0)
            {
                screen.WriteText(row, col, query, 0, right);
            }

            RenderBadge(screen, row, right, data.Footer, dim);
            return;
        }

        if (data.Footer.SearchActive)
        {
            // 查询提交态（栏关 — n/N 继续工作）：标题+提示 追加 n/N 导航提示 + 右对齐徽章
            var col = screen.WriteText(row, startCol, data.Footer.FullText, dim, right);
            screen.WriteText(row, col, $"{Figures.MiddotSeparator}n/N 跳转", dim, right);
            RenderBadge(screen, row, right, data.Footer, dim);
            return;
        }

        if (data.Footer.SelectMode)
        {
            // 选择模式：左标签（选区类型/选择模式）；有操作状态时优先展示状态（窄终端也不被提示挤掉），
            // 再追加可截断的键位提示。
            var accent = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
            var col = screen.WriteText(row, startCol, data.Footer.SelectLabel, accent, right);
            if (data.Footer.Status is { Length: > 0 } status)
            {
                col = screen.WriteText(row, col, $"{Figures.MiddotSeparator}{status}", accent, right);
                if (col + 2 < right)
                {
                    screen.WriteText(row, col, $"{Figures.MiddotSeparator}{data.Footer.SelectHint}", dim, right);
                }
                return;
            }
            screen.WriteText(row, col, $"{Figures.MiddotSeparator}{data.Footer.SelectHint}", dim, right);
            return;
        }

        screen.WriteText(row, startCol, data.Footer.FullText, dim, right);
    }

    /// <summary>搜索徽章右对齐（`N/M` — 无匹配 0/M 不渲染，对齐基准徽章只在有匹配时出现）。</summary>
    private static void RenderBadge(Screen screen, int row, int right, TranscriptFooterState footer, int dim)
    {
        if (footer.SearchCount == 0)
        {
            return;
        }

        var text = $"{footer.SearchCurrent}/{footer.SearchCount}";
        var col = Math.Max(FooterPaddingX, right - RuneWidth.OfText(text));
        screen.WriteText(row, col, text, dim, right);
    }
}
