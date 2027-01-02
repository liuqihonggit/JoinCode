namespace NativeTui.Core.Repl;

/// <summary>
/// 会话选择器条目 — NativeTui.Core 层 DTO（不依赖 abstractions 层）。
/// ReplShell/Program 负责把 abstractions 层 SessionPickerEntry 转换为本类型。
/// </summary>
/// <param name="SessionId">会话唯一标识（完整 ID，选择后回传命令侧）。</param>
/// <param name="Preview">会话标题（customTitle 或 ID 前缀 — 列表主行）。</param>
/// <param name="Metadata">元数据行（相对时间 · 分支 · 消息数 — 列表副行 dim）。</param>
public sealed record SessionPickerItem(string SessionId, string Preview, string Metadata);

/// <summary>
/// TUI 原生会话选择器对话框（/session /resume 命令选择历史会话 — 替代 CLI 简化版 Selector）：
/// 构造注入会话清单（IReadOnlyList&lt;SessionPickerItem&gt; — 宿主组装 + 跨层转换，组件零 IO），
/// **输入即模糊搜索**（TASK069-C2 — 与 QuickOpenDialog 同一 FuzzyMatcher 数据层：追加/退格即刻
/// 打分过滤、命中降序，选中与窗口归零）→ ↑↓ clamp 导航（焦点跟随滚动窗口，对齐
/// ModelPickerCoordinator 列词语义）→ enter 接受（SelectionTask TaskCompletionSource 完成回传
/// 选中 SessionId）/ esc 取消（完成 null）。
/// **每项两行**（TASK069-C1 — 对齐基准 LogSelector 的 label + dim description）：主行是会话标题，
/// 副行 dim 显示 ID 前 8 位 + 元数据；可见项数由终端行数推导（见 <see cref="MaxVisibleFor"/>）。
/// 渲染对齐 QuickOpenDialog/ModelPickerDialog 形态学（permission 色边框 + 标题 + dim footer）：
/// margin + 边框 + 标题 + 查询行 + 空行 + 会话列表（焦点行 ❯ suggestion 高亮）+ 溢出行 + 空行 + footer。
/// TCS 桥跨线程安全 — 引擎回合线程 await SelectionTask，TUI 主线程 TryHandleKey 完成TCS。
/// </summary>
public sealed class SessionPickerDialog : IScrollItem
{
    /// <summary>每项占用行数（标题主行 + 元数据副行）。</summary>
    public const int RowsPerItem = 2;

    /// <summary>终端行数未知时的兜底值（常见 80x24 终端）。</summary>
    public const int FallbackTerminalRows = 24;

    /// <summary>footer 快捷键行（对齐 QuickOpenDialog FooterText 形态）。</summary>
    private static readonly string FooterText =
        $"{Figures.UpArrow}{Figures.DownArrow} 选择{Figures.MiddotSeparator}enter 恢复{Figures.MiddotSeparator}esc 取消";

    /// <summary>固定行数 = margin 1 + 边框 1 + 标题 1 + 查询 1 + 空行 1 + 空行 1 + footer 1。</summary>
    private const int FixedRows = 7;

    /// <summary>查询行占位文案（空查询时 dim 显示）。</summary>
    private const string QueryPlaceholder = "输入以搜索会话…";

    /// <summary>无匹配提示（有关键字但零命中）。</summary>
    private const string NoMatchText = " 无匹配会话";

    private readonly IReadOnlyList<SessionPickerItem> _items;
    private readonly string _title;
    private IReadOnlyList<SessionPickerItem> _filtered;
    private string _query = string.Empty;
    private readonly TaskCompletionSource<string?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _selectedIndex;
    private bool _closed;

    /// <summary>创建会话选择器对话框 — items 为已排序已过滤的会话清单（宿主组装注入）。</summary>
    /// <param name="items">会话条目清单（空清单合法 — 显示空态提示）。</param>
    /// <param name="title">选择器标题（如"选择会话（当前仓库）"）。</param>
    /// <param name="terminalRows">终端总行数（决定可见项数；≤0 走 <see cref="FallbackTerminalRows"/>）。</param>
    public SessionPickerDialog(IReadOnlyList<SessionPickerItem> items, string title, int terminalRows = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
        _title = title;
        _filtered = items;
        MaxVisible = MaxVisibleFor(terminalRows);
    }

    /// <summary>可见项数上限 — 由终端行数推导（见 <see cref="MaxVisibleFor"/>）。</summary>
    public int MaxVisible { get; }

    /// <summary>
    /// 可见项数 = (终端行数 − 固定行 − 1 行溢出保留) ÷ 每项行数，至少 1 项。
    /// 对齐基准 LogSelector 的 <c>visibleOptionCount = (maxHeight - headerLines - 2) / 3</c>
    /// （基准按 3 行/项算，本对话框无项间隔故按 2 行）。
    /// </summary>
    /// <param name="terminalRows">终端总行数（≤0 用兜底值）。</param>
    /// <returns>可见项数（≥1）。</returns>
    public static int MaxVisibleFor(int terminalRows)
    {
        var rows = terminalRows > 0 ? terminalRows : FallbackTerminalRows;
        return Math.Max(1, (rows - FixedRows - 1) / RowsPerItem);
    }

    /// <summary>当前查询（空 = 全量清单，原顺序）。</summary>
    public string Query => _query;

    /// <summary>过滤后条数（与渲染同源 — 宿主/测试断言面）。</summary>
    public int FilteredCount => _filtered.Count;

    /// <summary>选择结果任务 — 命令侧 await 此任务等待用户选择。Enter 完成选中 SessionId，Esc 完成 null。</summary>
    public Task<string?> SelectionTask => _tcs.Task;

    /// <summary>是否已关闭（enter 接受或 esc 取消 — 宿主消费后移除对话框项）。</summary>
    public bool IsClosed => _closed;

    /// <summary>选中索引（clamp 于 [0, items.Count-1]）。</summary>
    public int SelectedIndex => _selectedIndex;

    /// <summary>可见项数 = min(MaxVisible, 过滤后条数)。</summary>
    public int VisibleCount => Math.Min(MaxVisible, _filtered.Count);

    /// <summary>折叠条数 = max(0, n - MaxVisible)。</summary>
    public int HiddenCount => Math.Max(0, _filtered.Count - VisibleCount);

    /// <summary>滚动窗口起点（焦点跟随）。</summary>
    public int WindowStart { get; private set; }

    /// <summary>
    /// 键位路由（模态契约 — 对话框激活期间全部吞掉返回 true）：
    /// ↑ 上移、↓ 下移、enter 接受焦点项、esc 取消；其余键静默吞掉。已关闭返回 false。
    /// </summary>
    public bool TryHandleKey(KeyPress key)
    {
        if (_closed)
        {
            return false;
        }

        if (key.Kind == KeyKind.Escape)
        {
            Cancel();
            return true;
        }

        if (key.Kind == KeyKind.Return)
        {
            AcceptSelection();
            return true;
        }

        if (key.Kind == KeyKind.UpArrow)
        {
            MoveFocus(-1);
            return true;
        }

        if (key.Kind == KeyKind.DownArrow)
        {
            MoveFocus(1);
            return true;
        }

        if (key.Kind == KeyKind.Backspace)
        {
            TrimQueryTail();
            return true;
        }

        if (!key.Ctrl && key.Kind is KeyKind.Char or KeyKind.Paste)
        {
            AppendQuery(key.Input);
            return true;
        }

        return true;
    }

    /// <summary>内容高度 = 固定 7 行 + 列表区（空态 1 行 / 可见项折行后实际行数）+ 溢出 0/1；关闭后 0。
    /// 折行开关关时每项回退旧 2 行骨架。</summary>
    public int MeasureHeight(int width) =>
        _closed ? 0 : FixedRows + ListRows(width) + OverflowRows;

    /// <summary>渲染：按固定行序绘制（关闭后不画）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        if (_closed)
        {
            return;
        }

        var row = frame.Y + 1;
        MessageRenderer.RenderPermissionBorder(screen, DialogLayout.RowFrame(frame, row++), theme);
        MessageRenderer.RenderModelTitle(screen, DialogLayout.RowFrame(frame, row++), theme, _title);
        RenderQueryRow(screen, DialogLayout.RowFrame(frame, row++));
        row++;
        row = RenderListRows(screen, frame, row, theme);
        if (HiddenCount > 0)
        {
            RenderOverflowRow(screen, DialogLayout.RowFrame(frame, row++));
        }

        row++;
        MessageRenderer.RenderModelShortcuts(screen, DialogLayout.RowFrame(frame, row), theme, FooterText);
    }

    /// <summary>列表区行数（空态 1 行提示占位；有项按可见项折行后实际行数求和）。</summary>
    private int ListRows(int width)
    {
        if (_filtered.Count == 0)
        {
            return 1;
        }

        var rows = 0;
        for (var i = 0; i < VisibleCount; i++)
        {
            rows += ItemRows(_filtered[WindowStart + i], width);
        }

        return rows;
    }

    /// <summary>单项折行行数 — 标题折行 + 元数据折行（折行开关关时恒 <see cref="RowsPerItem"/>）。</summary>
    private int ItemRows(SessionPickerItem item, int width)
    {
        var pad = TuiSpacing.DialogPaddingX;
        var titleLines = TitleLines(item, width);
        var idPrefix = item.SessionId.Length <= 8 ? item.SessionId : item.SessionId[..8];
        var metaLines = MetaLines(item, $"[{idPrefix}] ", pad, width);
        return titleLines.Length + metaLines.Length;
    }

    /// <summary>溢出行数（HiddenCount &gt; 0 时 1）。</summary>
    private int OverflowRows => HiddenCount > 0 ? 1 : 0;

    /// <summary>焦点移动 — clamp 不环绕 + 滚动窗口跟随。</summary>
    private void MoveFocus(int delta)
    {
        if (_filtered.Count == 0)
        {
            return;
        }

        _selectedIndex = Math.Clamp(_selectedIndex + delta, 0, _filtered.Count - 1);
        if (_selectedIndex < WindowStart)
        {
            WindowStart = _selectedIndex;
        }
        else if (_selectedIndex >= WindowStart + VisibleCount)
        {
            WindowStart = _selectedIndex - VisibleCount + 1;
        }
    }

    /// <summary>enter 接受 — TCS 完成选中 SessionId（无项时 null）并置关闭。</summary>
    private void AcceptSelection()
    {
        var selectedId = _selectedIndex < _filtered.Count ? _filtered[_selectedIndex].SessionId : null;
        _closed = true;
        _tcs.TrySetResult(selectedId);
    }

    /// <summary>esc 取消 — TCS 完成 null 并置关闭。</summary>
    private void Cancel()
    {
        _closed = true;
        _tcs.TrySetResult(null);
    }

    /// <summary>列表区渲染 — 空态 1 行 dim 提示；有项按滚动窗口绘制可见行。</summary>
    private int RenderListRows(Screen screen, Rect frame, int row, Theme theme)
    {
        if (_filtered.Count == 0)
        {
            var pad = TuiSpacing.DialogPaddingX;
            var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
            var text = _items.Count == 0 ? " 无可恢复的会话" : NoMatchText;
            screen.WriteText(row, frame.X + pad, text, dim, frame.Right - pad);
            return row + 1;
        }

        for (var i = 0; i < VisibleCount; i++)
        {
            var index = WindowStart + i;
            row += RenderItemRow(screen, DialogLayout.RowFrame(frame, row), theme, _filtered[index], index == _selectedIndex);
        }

        return row;
    }

    /// <summary>会话行渲染（标题折行 + 元数据折行；返回实际占用行数 — 对齐基准 LogSelector 的 label + dim description）：
    /// 主行 = 会话标题（焦点 ❯ suggestion + 空格 + suggestion 色；非焦点 2 空格缩进 + 默认样式）；
    /// 副行 = 4 空格缩进 dim「[ID前8位] 元数据」。
    /// TASK418：焦点行整行 SelectionBg 背景；标题/元数据命中字符叠加 Bold（各段独立子序列位置）。
    /// TASK423：折行开关开时标题/元数据按可用列宽折行，续行对齐到正文列；关时逐行回退旧截断骨架。</summary>
    private int RenderItemRow(Screen screen, Rect frame, Theme theme, SessionPickerItem item, bool focused)
    {
        var pad = TuiSpacing.DialogPaddingX;
        var left = frame.X + pad;
        var right = frame.Right - pad;
        var titleLines = TitleLines(item, frame.Width);
        var titlePositions = FuzzyMatcher.MatchPositions(_query, item.Preview);
        var bgOn = MessageRenderer.FocusRowBackgroundEnabled;

        if (focused)
        {
            var suggestionStyle = bgOn
                ? MessageRenderer.PickerRowStyle(theme, new TextStyle { Foreground = theme.Suggestion })
                : new TextStyle { Foreground = theme.Suggestion };
            var suggestion = screen.Styles.GetOrAdd(suggestionStyle);
            if (bgOn)
            {
                MessageRenderer.FillPickerRowBackground(screen, frame, theme);
            }

            screen[frame.Y, left] = new Cell(new Rune('❯'), suggestion, CellWidth.Default);
            screen.WriteText(frame.Y, left + 1, " ", suggestion, right);
            MessageRenderer.WritePickerMatchSegments(screen, frame, left + 2, titleLines[0], titlePositions, suggestionStyle, right);
            for (var c = 1; c < titleLines.Length; c++)
            {
                screen.WriteText(frame.Y + c, left + 2, titleLines[c], suggestion, right);
            }
        }
        else
        {
            screen.WriteText(frame.Y, left, "  ", 0, right);
            MessageRenderer.WritePickerMatchSegments(screen, frame, left + 2, titleLines[0], titlePositions, new TextStyle(), right);
            for (var c = 1; c < titleLines.Length; c++)
            {
                screen.WriteText(frame.Y + c, left + 2, titleLines[c], 0, right);
            }
        }

        var dimStyle = TuiTypography.Secondary(new TextStyle { Dim = true });
        var dim = screen.Styles.GetOrAdd(dimStyle);
        var idPrefix = item.SessionId.Length <= 8 ? item.SessionId : item.SessionId[..8];
        var prefix = $"[{idPrefix}] ";
        var metaLines = MetaLines(item, prefix, pad, frame.Width);
        var metaRow = frame.Y + titleLines.Length;
        var metadataFrame = frame with { Y = metaRow, Height = 1 };
        screen.WriteText(metaRow, left + 4, prefix, dim, right);
        MessageRenderer.WritePickerMatchSegments(
            screen, metadataFrame, left + 4 + prefix.Length, metaLines[0], FuzzyMatcher.MatchPositions(_query, item.Metadata), dimStyle, right);
        for (var c = 1; c < metaLines.Length; c++)
        {
            screen.WriteText(metaRow + c, left + 4, metaLines[c], dim, right);
        }

        return titleLines.Length + metaLines.Length;
    }

    /// <summary>标题折行（折行开关关时按旧显示宽截断单行；开时按 indicator 2 列后的可用列宽折行，至少 1 行）。</summary>
    private string[] TitleLines(SessionPickerItem item, int width)
    {
        var pad = TuiSpacing.DialogPaddingX;
        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return [TruncateToDisplayWidth(item.Preview, Math.Max(1, width - 2 * pad - 5))];
        }

        return PermissionTextWrap.Wrap(item.Preview, Math.Max(1, width - 2 * pad - 2));
    }

    /// <summary>元数据折行（折行开关关时按旧显示宽截断单行；开时按前缀后的可用列宽折行，至少 1 行）。</summary>
    private string[] MetaLines(SessionPickerItem item, string prefix, int pad, int width)
    {
        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return [TruncateToDisplayWidth(item.Metadata, Math.Max(1, width - 2 * pad - 7 - prefix.Length))];
        }

        var prefixWidth = RuneWidth.OfText(prefix);
        return PermissionTextWrap.Wrap(item.Metadata, Math.Max(1, width - 2 * pad - 4 - prefixWidth));
    }

    /// <summary>查询行渲染 — 空查询 dim 占位，有查询 " ❯ {query}"（对齐 QuickOpenDialog）。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    private void RenderQueryRow(Screen screen, Rect frame)
    {
        var pad = TuiSpacing.DialogPaddingX;
        var left = frame.X + pad;
        var right = frame.Right - pad;
        var dim = screen.Styles.GetOrAdd(TuiTypography.Hint(new TextStyle { Dim = true }));
        if (_query.Length == 0)
        {
            screen.WriteText(frame.Y, left, $" {Figures.Pointer} {QueryPlaceholder}", dim, right);
            return;
        }

        var text = TruncateToDisplayWidth(_query, Math.Max(1, frame.Width - 2 * pad - 4));
        screen.WriteText(frame.Y, left, $" {Figures.Pointer} {text}", 0, right);
    }

    /// <summary>追加查询文本（字符或粘贴块）并重过滤。</summary>
    private void AppendQuery(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        _query += text;
        RefreshFilter();
    }

    /// <summary>退格去尾并重过滤（空查询静默吞掉不关闭）。</summary>
    private void TrimQueryTail()
    {
        if (_query.Length == 0)
        {
            return;
        }

        _query = _query[..^1];
        RefreshFilter();
    }

    /// <summary>重过滤 — 空查询还原全量原顺序；否则 FuzzyMatcher 打分（&gt; 0 保留）降序，
    /// 同分按原序（时间新优先的自然顺序保持）；选中与窗口归零（查询变化焦点回首个结果）。</summary>
    private void RefreshFilter()
    {
        if (_query.Length == 0)
        {
            _filtered = _items;
        }
        else
        {
            _filtered = [.. _items
                .Select((item, index) => (Item: item, Index: index, Score: FuzzyMatcher.Match(_query, SearchKeyOf(item))))
                .Where(entry => entry.Score > FuzzyMatcher.ScoreNoMatch)
                .OrderByDescending(entry => entry.Score)
                .ThenBy(entry => entry.Index)
                .Select(entry => entry.Item)];
        }

        _selectedIndex = 0;
        WindowStart = 0;
    }

    /// <summary>模糊匹配键 — 会话 ID + 标题 + 元数据（屏幕上可见的三段信息，分支可搜）。
    /// 对齐基准 LogSelector L428-434：标题、分支、tag、PR 都在匹配范围内。</summary>
    private static string SearchKeyOf(SessionPickerItem item) => $"{item.SessionId} {item.Preview} {item.Metadata}";

    /// <summary>溢出行渲染 — 1 缩进 dim " … 及 N 项"。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    private void RenderOverflowRow(Screen screen, Rect frame)
    {
        var pad = TuiSpacing.DialogPaddingX;
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        screen.WriteText(frame.Y, frame.X + pad, $" … 及 {HiddenCount} 项", dim, frame.Right - pad);
    }

    /// <summary>显示宽截断 — 超宽时截到 maxWidth-1 显示列 + 尾缀 "…"。</summary>
    private static string TruncateToDisplayWidth(string text, int maxWidth)
    {
        if (RuneWidth.OfText(text) <= maxWidth)
        {
            return text;
        }

        var width = 0;
        var end = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var advance = RuneWidth.Of(rune);
            if (width + advance > maxWidth - 1)
            {
                break;
            }

            width += advance;
            end += rune.Utf16SequenceLength;
        }

        return string.Concat(text.AsSpan(0, end), "…");
    }

    /// <summary>单行 frame（Y 为该渲染行，高度 1）。</summary>
}
