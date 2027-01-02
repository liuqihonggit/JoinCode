namespace NativeTui.Core.Repl;

/// <summary>
/// TUI 问答对话框消息项 — 问答挂起时插入滚动区：顶边框 permission 色 + "Question i/n" 标题 +
/// 题号标签栏（多题且 AskQuestion.ShowTabs=1：已答 ✓ / 当前 [n] / 待答 dim）+
/// Header/问题描述 + 选项（焦点 ❯ suggestion；多选带 [x]/[ ] 前缀）+ 操作提示。
/// 状态源 = AskQuestionCoordinator，Begin 插入，提交/取消/后台回调关闭时移除。
/// </summary>
public sealed class AskQuestionDialogItem(AskQuestionCoordinator coordinator) : IScrollItem
{
    /// <summary>协调器（问题/焦点/选择状态的唯一来源）。</summary>
    public AskQuestionCoordinator Coordinator { get; } = coordinator;

    /// <summary>标签栏可见条件：开关开启且题目数 &gt; 1（单题/关闭时渲染与旧版逐字符一致）。</summary>
    private bool ShowTabsVisible => Coordinator.ShowTabs && Coordinator.QuestionCount > 1;

    /// <summary>内容高度 = margin1 + 边框1 + 标题1 + 标签栏(0/1) + 描述句折行 + 题干折行 + 空1 + 选项折行 + 空1 + 提示折行。
    /// 折行开关关时逐项回退旧单行骨架（header/question/hint 各 1 行、选项各 1 行）。</summary>
    public int MeasureHeight(int width) =>
        1 + 1 + 1 + (ShowTabsVisible ? 1 : 0)
            + HeaderLines(width).Length
            + QuestionLines(width).Length
            + 1
            + OptionRows(width)
            + 1
            + HintRows(width);

    /// <summary>描述句折行（折行开关关时恒 1 行；开时空描述折叠 0、非空按 3 列缩进后的可用列宽折行）。</summary>
    private string[] HeaderLines(int width)
    {
        var header = Coordinator.Current?.Header ?? string.Empty;
        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return [header];
        }

        return string.IsNullOrEmpty(header)
            ? []
            : PermissionTextWrap.Wrap(header, Math.Max(1, width - 3));
    }

    /// <summary>题干折行（折行开关关时恒 1 行；开时按 3 列缩进后的可用列宽折行，至少 1 行）。</summary>
    private string[] QuestionLines(int width)
    {
        var question = Coordinator.Current?.Question ?? string.Empty;
        return MessageRenderer.WrapLongTextEnabled
            ? PermissionTextWrap.Wrap(question, Math.Max(1, width - 3))
            : [question];
    }

    /// <summary>选项总行数（折行开关关时恒选项数；开时每项按标签列 5 列后的可用列宽折行，至少 1 行）。</summary>
    private int OptionRows(int width)
    {
        var options = Coordinator.Current?.Options;
        if (options is null || options.Count == 0)
        {
            return 0;
        }

        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return options.Count;
        }

        var rows = 0;
        foreach (var option in options)
        {
            rows += Math.Max(1, PermissionTextWrap.Wrap(option.Label, Math.Max(1, width - 5)).Length);
        }

        return rows;
    }

    /// <summary>底部提示折行结果（折行开关关时旧单行；开时按 1 列缩进后的可用列宽折行，每行统一补 1 列前导缩进）。</summary>
    private string[] HintLines(int width)
    {
        var hint = BuildHintText();
        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return [hint];
        }

        var wrapped = PermissionTextWrap.Wrap(hint.TrimStart(' '), Math.Max(1, width - 1));
        return wrapped.Length == 0 ? [" "] : wrapped.Select(static line => " " + line).ToArray();
    }

    /// <summary>底部提示行数（折行开关关时 1 行旧骨架；开时按折行结果行数，至少 1 行）。</summary>
    private int HintRows(int width) => Math.Max(1, HintLines(width).Length);

    /// <summary>底部提示文本 — 单选/多选措辞不同，多题标签栏可见时附 ←/→ 切题说明。</summary>
    private string BuildHintText()
    {
        var multiSelect = Coordinator.Current?.MultiSelect ?? false;
        var hint = multiSelect
            ? " ↑/↓ 移动 · 空格 切换 · 数字键 直选"
            : " ↑/↓ 选择 · 数字键 直选";
        if (ShowTabsVisible)
        {
            hint += " · ←/→ 切换题目";
        }

        return hint + (multiSelect ? " · Enter · Esc 取消" : " · Enter 确认 · Esc 取消");
    }

    /// <summary>渲染：按固定行序绘制（挂起被清除时只画空 margin）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        if (Coordinator.Current is not { } current)
        {
            return;
        }

        var row = frame.Y + 1;
        MessageRenderer.RenderPermissionBorder(screen, DialogLayout.RowFrame(frame, row++), theme);
        MessageRenderer.RenderPermissionTitle(screen, DialogLayout.RowFrame(frame, row++), theme,
            $"问题 {Coordinator.QuestionIndex + 1}/{Coordinator.Questions.Count}");
        if (ShowTabsVisible)
        {
            RenderTabs(screen, DialogLayout.RowFrame(frame, row++), theme);
        }

        foreach (var line in HeaderLines(frame.Width))
        {
            MessageRenderer.RenderPermissionDescription(screen, DialogLayout.RowFrame(frame, row++), theme, line);
        }

        foreach (var line in QuestionLines(frame.Width))
        {
            MessageRenderer.RenderPermissionDescription(screen, DialogLayout.RowFrame(frame, row++), theme, line);
        }

        row++;

        for (var i = 0; i < current.Options.Count; i++)
        {
            var option = current.Options[i];
            var focused = i == Coordinator.FocusIndex;
            var prefix = current.MultiSelect
                ? (Coordinator.SelectedIndices.Contains(i) ? "[x] " : "[ ] ")
                : string.Empty;
            var bodyLines = OptionBodyLines(option.Label, frame.Width);
            MessageRenderer.RenderPermissionOption(
                screen, DialogLayout.RowFrame(frame, row++), theme, i, prefix + bodyLines[0], focused);
            for (var c = 1; c < bodyLines.Length; c++)
            {
                RenderOptionContinuation(screen, DialogLayout.RowFrame(frame, row++), theme, bodyLines[c], focused);
            }
        }

        row++;
        var hintLines = HintLines(frame.Width);
        foreach (var line in hintLines)
        {
            RenderHintLine(screen, DialogLayout.RowFrame(frame, row++), line);
        }
    }

    /// <summary>题号标签栏 — 已答 ✓ Success / 当前 [n] Suggestion / 待答 dim；短标题按列宽截断，
    /// 窄屏先降级为纯序号，仍越界时由 WriteText 边界裁剪（不换行、不溢出）。</summary>
    private void RenderTabs(Screen screen, Rect frame, Theme theme)
    {
        var available = Math.Max(1, frame.Width - 1);
        var answeredStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Success });
        var currentStyle = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = theme.Suggestion }));
        var pendingStyle = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));

        var withTitles = BuildChips(withTitle: true);
        var totalWidth = withTitles.Sum(c => c.Width) + 2 * (withTitles.Count - 1);
        var chips = totalWidth <= available ? withTitles : BuildChips(withTitle: false);

        var col = frame.X + 1;
        for (var i = 0; i < chips.Count; i++)
        {
            if (i > 0)
            {
                col = screen.WriteText(frame.Y, col, "  ", pendingStyle, frame.Right);
            }

            var chip = chips[i];
            col = screen.WriteText(frame.Y, col, chip.Text, chip.Style, frame.Right);
        }

        List<(string Text, int Style, int Width)> BuildChips(bool withTitle)
        {
            var count = Coordinator.QuestionCount;
            var bodies = new (string Body, int Style)[count];
            var baseWidths = new int[count];
            var bodyTotal = 0;
            for (var i = 0; i < count; i++)
            {
                var n = (i + 1).ToString();
                string body;
                int style;
                if (i == Coordinator.QuestionIndex)
                {
                    body = $"[{n}]";
                    style = currentStyle;
                }
                else if (Coordinator.IsAnswered(i))
                {
                    body = $"✓ {n}";
                    style = answeredStyle;
                }
                else
                {
                    body = n;
                    style = pendingStyle;
                }

                var width = RuneWidth.OfText(body);
                bodies[i] = (body, style);
                baseWidths[i] = width;
                bodyTotal += width;
            }

            // 标题预算按全部题目共享剩余宽度分配（均分余数给前几题），避免长标题各自撑满宽度
            // 导致整行回退为纯序号；预算不足时留空标题，由外层 totalWidth 判定降级。
            var titleBudget = new int[count];
            if (withTitle)
            {
                var fixedWidth = bodyTotal + 2 * (count - 1) + count;
                var remaining = available - fixedWidth;
                if (remaining >= count * 2)
                {
                    var share = remaining / count;
                    var extra = remaining % count;
                    for (var i = 0; i < count; i++)
                    {
                        titleBudget[i] = share + (i < extra ? 1 : 0);
                    }
                }
            }

            var list = new List<(string, int, int)>(count);
            for (var i = 0; i < count; i++)
            {
                var body = bodies[i].Body;
                var style = bodies[i].Style;
                if (withTitle && titleBudget[i] > 0)
                {
                    var title = ShortTitle(Coordinator.Questions[i]);
                    if (title.Length > 0)
                    {
                        body = $"{body} {TruncateToWidth(title, titleBudget[i])}";
                    }
                }

                list.Add((body, style, RuneWidth.OfText(body)));
            }

            return list;
        }
    }

    /// <summary>题目标题短取 — Header 为空时回退 Question（标签栏只取首行短句）。</summary>
    private static string ShortTitle(TuiAskQuestion question) =>
        string.IsNullOrWhiteSpace(question.Header) ? question.Question : question.Header;

    /// <summary>显示宽截断 — 超宽时截到 maxWidth-1 显示列 + 尾缀 "…"（RuneWidth 计量，CJK 2 列）。</summary>
    private static string TruncateToWidth(string text, int maxWidth)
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

    /// <summary>选项标签折行（折行开关关时恒单行；开时按标签列 5 列后的可用列宽折行，至少 1 行）。</summary>
    private string[] OptionBodyLines(string label, int width) =>
        MessageRenderer.WrapLongTextEnabled
            ? PermissionTextWrap.Wrap(label, Math.Max(1, width - 5))
            : [label];

    /// <summary>选项续行渲染 — 标签列 5 列对齐，焦点档沿用 suggestion 色、非焦点默认色。</summary>
    private static void RenderOptionContinuation(Screen screen, Rect frame, Theme theme, string text, bool focused)
    {
        var style = focused
            ? screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = theme.Suggestion }))
            : 0;
        screen.WriteText(frame.Y, frame.X, new string(' ', 5), 0, frame.Right);
        screen.WriteText(frame.Y, frame.X + 5, text, style, frame.Right);
    }

    /// <summary>提示行渲染 — dim 整行（折行续行同 1 列缩进）。</summary>
    private static void RenderHintLine(Screen screen, Rect frame, string text) =>
        screen.WriteText(frame.Y, frame.X, text, screen.Styles.GetOrAdd(TuiTypography.Hint(new TextStyle { Dim = true })), frame.Right);

    /// <summary>单行 frame（Y 为该渲染行，高度 1）。</summary>
}
