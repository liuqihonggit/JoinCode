namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK427 功能 2 — 回底胶囊 hover affordance 测试：MouseController Move 事件在胶囊命中位置
/// <see cref="ReplView.JumpToBottomPillHovered"/>，移出清 false；HoverHighlight 关闭时不生效；
/// hover 渲染把徽标前景切 <c>Suggestion</c> 强调色，非 hover 保持原徽标样式。
/// </summary>
public sealed class JumpToBottomPillHoverTests
{
    private static ReplShell CreateShell(IReadOnlyList<IScrollItem> seeds)
    {
        var engine = new FakeReplEngine();
        var output = new StringWriter();
        var shell = new ReplShell(
            engine,
            new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
            output,
            new ReplShellOptions
            {
                Inline = false,
                SizeSource = new FakeTerminalSizeSource(80, 24),
                SeedMessages = seeds,
                Selection = new SelectionState(static () => 0),
            });
        shell.SeedContent();
        return shell;
    }

    private static List<IScrollItem> TallSeeds(int count)
    {
        var seeds = new List<IScrollItem>();
        for (var i = 0; i < count; i++)
        {
            seeds.Add(new UserMessageItem($"消息{i}"));
        }

        return seeds;
    }

    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    private static (int Row, int Col) LocatePill(Screen screen)
    {
        for (var row = 0; row < screen.Rows; row++)
        {
            for (var col = 0; col < screen.Cols; col++)
            {
                if (MatchAt(screen, row, col, "回到底部"))
                {
                    return (row, col);
                }
            }
        }

        throw new InvalidOperationException("渲染帧上未找到回底胶囊文案");
    }

    private static bool MatchAt(Screen screen, int row, int startCol, string text)
    {
        var col = startCol;
        foreach (var ch in text)
        {
            while (col < screen.Cols && screen[row, col].Width == CellWidth.SpacerTail)
            {
                col++;
            }

            if (col >= screen.Cols || screen[row, col].Value.ToString() != ch.ToString())
            {
                return false;
            }

            col++;
        }

        return true;
    }

    [Fact]
    public void MoveOverPill_SetsHovered_MoveAwayClears()
    {
        var shell = CreateShell(TallSeeds(30));
        shell.View.JumpToBottomPill = true;
        shell.RenderAndFlush();
        Assert.True(shell.View.Messages.Sticky);

        shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        shell.RenderAndFlush();
        Assert.False(shell.View.Messages.Sticky);

        var front = shell.FrontBuffer;
        Assert.NotNull(front);
        var (row, col) = LocatePill(front);

        shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, col, row));
        Assert.True(shell.View.JumpToBottomPillHovered);

        shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, 0, 0));
        Assert.False(shell.View.JumpToBottomPillHovered);
    }

    [Fact]
    public void HoverHighlightDisabled_PillHoveredStaysFalse()
    {
        var previous = Environment.GetEnvironmentVariable("JCC_NO_HOVER");
        try
        {
            Environment.SetEnvironmentVariable("JCC_NO_HOVER", "1");
            var shell = CreateShell(TallSeeds(30));
            shell.View.JumpToBottomPill = true;
            shell.RenderAndFlush();
            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
            shell.RenderAndFlush();

            var front = shell.FrontBuffer;
            Assert.NotNull(front);
            var (row, col) = LocatePill(front);
            shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, col, row));

            Assert.False(shell.View.JumpToBottomPillHovered);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_NO_HOVER", previous);
        }
    }

    [Fact]
    public void Hovered_RenderSwitchesBadgeForegroundToSuggestion()
    {
        var shell = CreateShell(TallSeeds(30));
        shell.View.JumpToBottomPill = true;
        shell.RenderAndFlush();
        shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        shell.RenderAndFlush();

        var front = shell.FrontBuffer;
        Assert.NotNull(front);
        var (row, col) = LocatePill(front);
        shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, col, row));
        shell.RenderAndFlush();

        var hovered = shell.FrontBuffer;
        Assert.NotNull(hovered);
        var hoveredStyle = hovered.Styles.Get(hovered[row, col].StyleId);
        Assert.Equal(Theme.Dark.Suggestion, hoveredStyle.Foreground);

        shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, 0, 0));
        shell.RenderAndFlush();
        var plain = shell.FrontBuffer;
        Assert.NotNull(plain);
        var plainStyle = plain.Styles.Get(plain[row, col].StyleId);
        Assert.NotEqual(Theme.Dark.Suggestion, plainStyle.Foreground);
    }
}

/// <summary>
/// TASK427 功能 3 — 选区复制轻提示测试（<c>Interaction.CopyFeedback</c>，默认 1）：
/// Release 自动复制与 Ctrl+C 复制选区成功后入队单行「已复制选中文本 · N 字符 / N 行」通知；
/// 开关 0 静默复制不入队；纯空白/空文本既有拦截不变。文案口径经 <see cref="MouseController.FormatCopyFeedback"/>
/// 单测覆盖，拖拽 Release 与 Ctrl+C 两条集成路径各覆盖一条。
/// </summary>
public sealed class SelectionCopyFeedbackTests
{
    private static ReplShell CreateShell(List<string> copies, IReadOnlyList<IScrollItem> seeds)
    {
        var engine = new FakeReplEngine();
        var output = new StringWriter();
        var shell = new ReplShell(
            engine,
            new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
            output,
            new ReplShellOptions
            {
                Inline = true,
                SizeSource = new FakeTerminalSizeSource(80, 24),
                SeedMessages = seeds,
                Selection = new SelectionState(static () => 0),
                CopySelection = copies.Add,
            });
        shell.SeedContent();
        return shell;
    }

    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    private static (int Row, int Col) LocateWord(Screen screen, string word)
    {
        for (var row = 0; row < screen.Rows; row++)
        {
            for (var col = 0; col < screen.Cols - word.Length; col++)
            {
                if (RowText.Of(screen, row, col, word.Length) == word)
                {
                    return (row, col);
                }
            }
        }

        return (0, 0);
    }

    private static List<IScrollItem> SeedWord() =>
        [new AssistantMessageItem("hello world 鼠标选区测试")];

    [Fact]
    public void DragRelease_Copied_EnqueuesCharacterCountFeedback()
    {
        var copies = new List<string>();
        var shell = CreateShell(copies, SeedWord());
        shell.RenderAndFlush();

        var front = shell.FrontBuffer;
        Assert.NotNull(front);
        var (row, col) = LocateWord(front, "hello");
        shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        for (var c = 1; c <= 4; c++)
        {
            shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + c, row));
        }
        shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col, row));

        Assert.Single(copies);
        Assert.Equal("hello", copies[0]);
        var notifications = shell.View.Footer.Notifications;
        Assert.NotNull(notifications);
        Assert.Equal("已复制选中文本 · 5 字符", notifications.Current);
        // 优先级保持 Medium（高优先级通知抢占由 ReplNotifications 侧语义承载）；时长复用 NoPromptNoticeMs。
        Assert.Equal(NotificationPriority.Medium, notifications.CurrentPriority);
    }

    [Fact]
    public void CtrlC_SelectionCopied_EnqueuesCopyFeedback()
    {
        var copies = new List<string>();
        var shell = CreateShell(copies, SeedWord());
        shell.RenderAndFlush();

        var front = shell.FrontBuffer;
        Assert.NotNull(front);
        var (row, col) = LocateWord(front, "hello");
        shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        for (var c = 1; c <= 4; c++)
        {
            shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + c, row));
        }
        shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col, row));
        Assert.Single(copies);

        shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, "c", Ctrl: true));
        Assert.Equal(2, copies.Count);
        var notifications = shell.View.Footer.Notifications;
        Assert.NotNull(notifications);
        Assert.Contains("已复制选中文本 · 5 字符", notifications.Current);
        Assert.Equal(NotificationPriority.Medium, notifications.CurrentPriority);
    }

    [Fact]
    public void SwitchOff_CopiedWithoutEnqueueingFeedback()
    {
        var previous = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_INTERACTION_COPYFEEDBACK");
        try
        {
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_INTERACTION_COPYFEEDBACK", "0");
            var copies = new List<string>();
            var shell = CreateShell(copies, SeedWord());
            shell.RenderAndFlush();

            var front = shell.FrontBuffer;
            Assert.NotNull(front);
            var (row, col) = LocateWord(front, "hello");
            shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
            for (var c = 1; c <= 4; c++)
            {
                shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, col + c, row));
            }
            shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, col, row));

            Assert.Single(copies);
            var notifications = shell.View.Footer.Notifications;
            Assert.NotNull(notifications);
            Assert.Null(notifications.Current);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_INTERACTION_COPYFEEDBACK", previous);
        }
    }

    [Theory]
    [InlineData("hello", "已复制选中文本 · 5 字符")]
    [InlineData("hello world", "已复制选中文本 · 11 字符")]
    [InlineData("a\nb", "已复制选中文本 · 2 行")]
    [InlineData("a\nb\nc", "已复制选中文本 · 3 行")]
    [InlineData("a\n", "已复制选中文本 · 1 行")]
    public void FormatCopyFeedback_FormatsByLinesOrChars(string text, string expected)
    {
        Assert.Equal(expected, MouseController.FormatCopyFeedback(text));
    }
}
