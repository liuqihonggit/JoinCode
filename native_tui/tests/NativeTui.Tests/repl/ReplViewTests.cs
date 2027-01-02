namespace NativeTui.Tests.Repl;

/// <summary>
/// REPL 整屏组装 golden 测试 — 对齐基准 REPL.tsx bottom slot 布局（自底向上）：
/// footer 1 行（paddingX=2）+ 输入底边线 1 行 + 输入文本 1 行 + 输入顶边线 1 行
/// + 间隔 1 行（输入框 marginTop=1），其余全部给消息滚动区（sticky 钉底，消息项 = marginTop 1 + 正文 1）。
/// </summary>
public sealed class ReplViewTests
{
    [Fact]
    public void Layout_MessagesGapInputFooter()
    {
        using var screen = new Screen(cols: 40, rows: 10);
        var view = new ReplView { Input = "hi", CursorCol = 2, Footer = new FooterState { Mode = PermissionMode.Ask } };
        view.Messages.Add(new UserMessageItem("hello world"));
        view.Render(screen, Theme.Dark);

        // TASK422（cols=40 → 主列 gutter=1，内区列 1..38 宽 38；输入框内部左右 padding 1）：
        // footer：最后 1 行，自列 1 起
        Assert.StartsWith("⏵⏵ 询问模式 已开启", RowText.Of(screen, 9, 1, 38).TrimEnd());
        // 输入框：顶边线行 5 / 文本行 6 / 底边线行 7（各占内区 38 列，边框线占满整框）
        Assert.Equal(new string('─', 38), RowText.Of(screen, 5, 1, 38));
        Assert.Equal(new string('─', 38), RowText.Of(screen, 7, 1, 38));
        // 输入文本行 6：❯ 自列 2 起（列 1 + pad 1）；光标 offset 2 → 屏幕列 6 反色空格
        Assert.Equal("❯ hi", RowText.Of(screen, 6, 2, 4).TrimEnd());
        var inverse = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        Assert.Equal(inverse, screen[6, 6].StyleId);
        // 输入框下方间隔行 8（InputGapY=1）
        Assert.Equal(Cell.Blank, screen[8, 1]);
        // 消息区行 0-4：margin 行 0 空白 + 灰底正文行 1（自列 1 起）
        Assert.Equal(Cell.Blank, screen[0, 1]);
        Assert.Equal("❯ hello world", RowText.Of(screen, 1, 1, 13));
        var bg = screen.Styles.GetOrAdd(new TextStyle { Background = Theme.Dark.UserMessageBackground });
        Assert.Equal(bg, screen[1, 14].StyleId);
    }

    [Fact]
    public void ManyMessages_StickyShowsLast()
    {
        using var screen = new Screen(cols: 20, rows: 24);
        var view = new ReplView();
        for (var i = 0; i < 15; i++)
        {
            view.Messages.Add(new UserMessageItem($"m{i}"));
        }

        view.Render(screen, Theme.Dark);
        // TASK422（cols=20 → gutter 0；消息项间 BlockGap=1）：消息区高 19（24-5），15 条×2 + 14 间隔 = 44 行，
        // sticky → 可见尾部 m9..m14（每条正文占 pitch 3 行：margin / 正文 / 间隔）
        Assert.Equal("❯ m9", RowText.Of(screen, 1, 0, 5).TrimEnd());
        Assert.Equal("❯ m14", RowText.Of(screen, 16, 0, 6).TrimEnd());
        // 输入框/footer 不被消息挤占
        Assert.Equal('─', (char)screen[19, 0].Value.Value);
        Assert.StartsWith("? 查看快捷键", RowText.Of(screen, 23, 0, 18).TrimEnd());
    }

    [Fact]
    public void Busy_DimPointerAndInterruptHint()
    {
        using var screen = new Screen(cols: 80, rows: 10);
        var view = new ReplView { Input = "", CursorCol = 0, Footer = new FooterState { Busy = true, Mode = PermissionMode.Ask } };
        view.Render(screen, Theme.Dark);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        // TASK422（cols=80 gutter=2 + 内部 padding=1）：输入区行 5-7，❯ 在列 3；footer 行 9 自列 2 起
        Assert.Equal(dim, screen[6, 3].StyleId);
        Assert.Contains(" · esc 打断", RowText.Of(screen, 9, 2, 76).TrimEnd());
    }

    [Fact]
    public void FooterNotification_TwoRowFooterShiftsInputUp()
    {
        using var screen = new Screen(cols: 60, rows: 11);
        var view = new ReplView
        {
            Footer = new FooterState { Mode = PermissionMode.Plan, AgentsHint = "← agents", LoginError = "未登录 · 运行 /login", Notification = "◐ 中等 · /effort" },
        };
        view.Render(screen, Theme.Dark);
        // TASK069 N3 — 窄屏（60&lt;80）footer 三行（行 8-10）：行 8 左模式串（LoginError 独立行 9 不覆盖）、
        // 行 9 右登录错误（右对齐基准 = footer frame.Right = 58）、行 10 右通知
        Assert.StartsWith("⏸ 计划模式 已开启", RowText.Of(screen, 8, 2, 40).TrimEnd());
        // 登录错误 20 屏幕列（中文每字 2 列）→ 起始 col 38（Right=58）
        Assert.Equal("未登录 · 运行 /login", RowText.Of(screen, 9, 38, 20));
        // 通知 16 屏幕列（◐ 1 + 空格 1 + 中等 4 + " · " 3 + /effort 7）→ 起始 col 42
        Assert.Equal("◐ 中等 · /effort", RowText.Of(screen, 10, 42, 16));
        // TASK422（cols=60 gutter=2，内区列 2..57 宽 56，右 padding 1）：
        // 输入区上移 1 行并再叠 InputGapY：底边线 6 / 文本 5 / 顶边线 4（TASK418 计划模式标签叠写顶边线右端，右缘内收 1 列）
        Assert.Equal(new string('─', 51) + "plan" + "─", RowText.Of(screen, 4, 2, 56));
        Assert.Equal(new string('─', 56), RowText.Of(screen, 6, 2, 56));
        Assert.Equal('❯', (char)screen[5, 3].Value.Value);
    }

    [Fact]
    public void MixedMessages_AllItemKindsRender()
    {
        using var screen = new Screen(cols: 40, rows: 24);
        var view = new ReplView();
        view.Messages.Add(new UserMessageItem("question"));
        view.Messages.Add(new AssistantMessageItem("answer"));
        view.Messages.Add(new ToolCallItem("Read", "src/main.rs"));
        view.Messages.Add(new ToolResultItem("42 lines"));
        view.Render(screen, Theme.Dark);

        // TASK422（cols=40 gutter=1 + BlockGap=1）：内容 4×2 + 3 间隔 = 11 行 < 消息区，从顶部渲染；
        // 各条正文落在行 1/4/7/10，全部自列 1 起对齐主列（工具结果内部缩进 2 列 → ⎿ 在列 3）
        Assert.Equal("❯ question", RowText.Of(screen, 1, 1, 10).TrimEnd());
        Assert.Equal($"{Figures.MessageBullet} answer", RowText.Of(screen, 4, 1, 8).TrimEnd());
        Assert.Equal($"{Figures.MessageBullet} Read(src/main.rs)", RowText.Of(screen, 7, 1, 20).TrimEnd());
        Assert.Equal($"{Figures.ToolResultIndent}42 lines", RowText.Of(screen, 10, 1, 13).TrimEnd());
    }

    /// <summary>软折行高度链（DSG044 L3）：长输入按终端宽折为多视觉行 → 输入区高度随视觉行增长。</summary>
    [Fact]
    public void MeasureContentHeight_SoftWrappedInput_GrowsWithVisualLines()
    {
        var view = new ReplView { Input = new string('a', 80), CursorCol = 0, Footer = new FooterState { Mode = PermissionMode.Auto } };
        // TASK422（cols=20 gutter=0，内部 padding=1，折行宽 16）：80 字符 → 5 视觉行 → 输入区 7；
        // chrome = 消息区顶间隔 1 + 输入 7 + 底间隔 1(InputGapY) + 尾间隔 1 + footer 1 = 11
        Assert.Equal(11, view.MeasureContentHeight(cols: 20));
        // 宽终端零折行：输入区 3 → chrome = 1 + 3 + 1 + 1 + 1 = 7
        Assert.Equal(7, view.MeasureContentHeight(cols: 120));
    }

    /// <summary>软折行光标投影（DSG044 L3）：光标在折行后段 → 行号落在第 2 视觉行（旧行为光标超右界不画）。</summary>
    [Fact]
    public void InputCursorPos_SoftWrappedCursor_SecondVisualLineRow()
    {
        var view = new ReplView { Input = new string('a', 20) + "bc", CursorCol = 22, Footer = new FooterState { Mode = PermissionMode.Auto } };
        // TASK422（cols=20 gutter=0，内部 padding=1）：光标 offset 22 → 第 2 视觉行，续行顶格 + pad 1 → col 7
        var pos = view.InputCursorPos(contentRows: 10, cols: 20, cursorCol: 22);
        Assert.Equal(7, pos.Col);
        // 行：10 - footer 1 - 下方留白 1 - 输入区 4（2 视觉行+2）+ 1 + 视觉行 1 = 6
        Assert.Equal(6, pos.Row);
    }

    [Fact]
    public void MeasureContentHeight_MessagesPlusGapInputFooter()
    {
        var view = new ReplView { Footer = new FooterState { Mode = PermissionMode.Auto } };
        view.Messages.Add(new UserMessageItem("hello"));
        view.Messages.Add(new UserMessageItem("world"));
        // TASK422（cols=40 gutter=1 + BlockGap=1）：消息 2×2 + 项间隔 1 = 5；
        // chrome = 顶部间隔 1 + 输入 3 + 下方留白 1 + 尾间隔 1 + footer 1 = 7 → 合计 12
        Assert.Equal(12, view.MeasureContentHeight(cols: 40));
    }

    [Fact]
    public void MeasureContentHeight_TwoRowFooter_AddsOneRow()
    {
        var view = new ReplView { Footer = new FooterState { Notification = "◐ medium · /effort" } };
        view.Messages.Add(new UserMessageItem("hello"));
        // TASK422：消息 2 + chrome（顶部间隔 1 + 输入 3 + 下方留白 1 + 尾间隔 1 + footer 2）= 2 + 8 = 10
        Assert.Equal(10, view.MeasureContentHeight(cols: 40));
    }

    [Fact]
    public void SuggestionsActive_RenderedBetweenInputAndFooter()
    {
        using var screen = new Screen(cols: 40, rows: 12);
        var view = new ReplView
        {
            Input = "/he",
            CursorCol = 3,
            Footer = new FooterState { Mode = PermissionMode.Auto },
            Suggestions =
            [
                new CommandSuggestion("help", "显示帮助", [], IsHidden: false),
                new CommandSuggestion("hello", "问候", [], IsHidden: false),
            ],
            SuggestionIndex = 0,
            SuggestionNameColumnWidth = 11,
        };
        view.Render(screen, Theme.Dark);

        // TASK422（cols=40 gutter=1，内区列 1..38 宽 38）：自底向上 footer 行 11（自列 1 起）/
        // 前留白行 10 / 建议区行 6-9（SuggestionPaddingY=1 上下各 1，内容行 7-8 自列 2 起，SuggestionPaddingX=1）/
        // 后留白行 5 / 输入底边线 4 / 文本 3 / 顶边线 2
        Assert.StartsWith("? 查看快捷键", RowText.Of(screen, 11, 1, 20).TrimEnd());
        Assert.Equal("⌘ /help      显示帮助", RowText.Of(screen, 7, 2, 24).TrimEnd());
        Assert.Equal("⌘ /hello     问候", RowText.Of(screen, 8, 2, 24).TrimEnd());
        Assert.Equal(new string('─', 38), RowText.Of(screen, 4, 1, 38));
        Assert.Equal("❯ /he", RowText.Of(screen, 3, 2, 5).TrimEnd());
        Assert.Equal(new string('─', 38), RowText.Of(screen, 2, 1, 38));
        // 选中首项 Suggestion 色（TASK418 焦点行背景条开启：前景 Suggestion + 背景 SelectionBg；TASK422 内容自列 2 起）
        var selected = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Background = Theme.Dark.SelectionBg });
        Assert.Equal(selected, screen[7, 2].StyleId);
    }

    [Fact]
    public void SuggestionsInactive_LayoutUnchanged()
    {
        using var screen = new Screen(cols: 40, rows: 10);
        var view = new ReplView { Input = "hi", CursorCol = 2, Footer = new FooterState { Mode = PermissionMode.Auto } };
        view.Render(screen, Theme.Dark);

        // 建议未激活：TASK422 下为 footer 行 9 / 间隔 8 / 输入框 5-7（主列 gutter=1，内区列 1..38 宽 38；列 1 + pad 1 → ❯ 列 2）
        Assert.Equal(new string('─', 38), RowText.Of(screen, 5, 1, 38));
        Assert.Equal(new string('─', 38), RowText.Of(screen, 7, 1, 38));
        Assert.StartsWith("? 查看快捷键", RowText.Of(screen, 9, 1, 20).TrimEnd());
        Assert.Equal("❯ hi", RowText.Of(screen, 6, 2, 4).TrimEnd());
    }

    [Fact]
    public void ScrollAway_ShowsHintRow_AndRestoresLayoutAtBottom()
    {
        using var screen = new Screen(cols: 60, rows: 12);
        var view = new ReplView();
        for (var i = 0; i < 10; i++)
        {
            view.Messages.Add(new UserMessageItem($"m{i}"));
        }

        view.Render(screen, Theme.Dark);
        Assert.True(view.Messages.Sticky);
        Assert.StartsWith("? 查看快捷键", RowText.Of(screen, 11, 2, 20).TrimEnd());
        // TASK422：钉底时 chrome = footer 行 11 / 间隔行 10 / 输入框行 7-9（内区列 2..57 宽 56）→ 底边线行 9
        Assert.Equal(new string('─', 56), RowText.Of(screen, 9, 2, 56));

        view.Messages.ScrollBy(-3);
        view.Render(screen, Theme.Dark);
        Assert.False(view.Messages.Sticky);
        // 滚离提示占用 footer 左侧状态槽（替换快捷键提示），footer 仍 1 行、输入区不上移
        var footerRow = RowText.Of(screen, 11, 0, 60);
        Assert.Contains(ReplView.ScrollAwayHint, footerRow);
        Assert.DoesNotContain("? 查看快捷键", footerRow);
        Assert.Equal(new string('─', 56), RowText.Of(screen, 9, 2, 56));

        view.Messages.ScrollToBottom();
        view.Render(screen, Theme.Dark);
        Assert.True(view.Messages.Sticky);
        Assert.DoesNotContain(ReplView.ScrollAwayHint, RowText.Of(screen, 11, 0, 60));
        Assert.StartsWith("? 查看快捷键", RowText.Of(screen, 11, 2, 20).TrimEnd());
        Assert.Equal(new string('─', 56), RowText.Of(screen, 9, 2, 56));
    }

    [Fact]
    public void ScrollAway_ShortContent_NoHint()
    {
        using var screen = new Screen(cols: 60, rows: 12);
        var view = new ReplView();
        view.Messages.Add(new UserMessageItem("only"));
        view.Render(screen, Theme.Dark);

        view.Messages.ScrollBy(-3);
        view.Render(screen, Theme.Dark);

        Assert.Equal(0, view.Messages.MaxScroll);
        Assert.DoesNotContain(ReplView.ScrollAwayHint, RowText.Of(screen, 11, 0, 60));
        Assert.StartsWith("? 查看快捷键", RowText.Of(screen, 11, 2, 20).TrimEnd());
    }

    [Fact]
    public void MeasureContentHeight_WithSuggestions_AddsSuggestionRows()
    {
        var view = new ReplView
        {
            Footer = new FooterState { Mode = PermissionMode.Auto },
            Suggestions = [new("help", "h", [], IsHidden: false)],
        };
        view.Messages.Add(new UserMessageItem("hello"));
        // TASK422：消息 2 + chrome（footer 1 + 前留白 1 + 建议区 3 + 后留白 1 + 输入 3 + 下方留白 1 + 尾间隔 1）= 2 + 11 = 13
        Assert.Equal(13, view.MeasureContentHeight(cols: 40));
    }
}
