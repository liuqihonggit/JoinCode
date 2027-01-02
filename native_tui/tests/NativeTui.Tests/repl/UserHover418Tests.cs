namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 C-20 用户消息 hover 背景测试 — 开关 <c>Message.UserHoverBackground</c>（默认 1）：
/// 悬停为真时整行背景切 <c>UserMessageBackgroundHover</c>，前景/❯/文字列保持不变；
/// 开关关或未悬停时回退 <c>UserMessageBackground</c>。开关经环境变量覆盖，用例前后还原。
/// </summary>
public sealed class UserHover418Tests
{
    /// <summary>用户消息 hover 背景开关环境变量名。</summary>
    private const string HoverBackgroundEnv = "JCC_TUI_PARAM_MESSAGE_USERHOVERBACKGROUND";

    [Fact]
    public void Hovered_SwitchOn_BackgroundIsHoverColor()
    {
        // 默认开关 1：悬停 → 整行 hover 底色，❯ 与正文样式同步带 hover 底。
        using var screen = new Screen(cols: 20, rows: 1);

        MessageRenderer.RenderUser(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hi", isHovered: true);

        var hoverBg = Theme.Dark.UserMessageBackgroundHover;
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = hoverBg });
        // TASK426 排版层级：❯ 指针 Suggestion 强调色 + Strong 加粗；hover 背景不破坏指针/正文样式。
        var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Bold = true, Background = hoverBg });
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = hoverBg });
        Assert.Equal(pointer, screen[0, 0].StyleId);
        Assert.Equal(pointer, screen[0, 1].StyleId);
        Assert.Equal(body, screen[0, 2].StyleId);
        Assert.Equal(fill, screen[0, 19].StyleId);
        Assert.Equal($"{Figures.Pointer} hi ", RowText.Of(screen, 0, 0, 5));
    }

    [Fact]
    public void NotHovered_BackgroundStaysNormal()
    {
        using var screen = new Screen(cols: 20, rows: 1);

        MessageRenderer.RenderUser(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hi", isHovered: false);

        var normalBg = Theme.Dark.UserMessageBackground;
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = normalBg });
        var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Bold = true, Background = normalBg });
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = normalBg });
        Assert.Equal(pointer, screen[0, 0].StyleId);
        Assert.Equal(body, screen[0, 2].StyleId);
        Assert.Equal(fill, screen[0, 19].StyleId);
    }

    [Fact]
    public void Hovered_SwitchOff_FallsBackToNormalBackground()
    {
        var previous = Environment.GetEnvironmentVariable(HoverBackgroundEnv);
        try
        {
            Environment.SetEnvironmentVariable(HoverBackgroundEnv, "0");
            using var screen = new Screen(cols: 20, rows: 1);

            MessageRenderer.RenderUser(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hi", isHovered: true);

            var normalBg = Theme.Dark.UserMessageBackground;
            var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Bold = true, Background = normalBg });
            var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = normalBg });
            Assert.Equal(pointer, screen[0, 0].StyleId);
            Assert.Equal(body, screen[0, 2].StyleId);
            Assert.Equal($"{Figures.Pointer} hi ", RowText.Of(screen, 0, 0, 5));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HoverBackgroundEnv, previous);
        }
    }

    [Fact]
    public void Hovered_ItemRoute_PassesHoverStateToRenderer()
    {
        // 链路：UserMessageItem.IsHovered → RenderUser(isHovered)；悬停项整行 hover 底色。
        using var screen = new Screen(cols: 20, rows: 2);
        var item = new UserMessageItem("hi") { IsHovered = true };

        item.Render(screen, new Rect(0, 0, 20, 2), Theme.Dark);

        var hoverBg = Theme.Dark.UserMessageBackgroundHover;
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = hoverBg });
        var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Bold = true, Background = hoverBg });
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = hoverBg });
        // 正文画在 frame.Y+1 = row1
        Assert.Equal(pointer, screen[1, 0].StyleId);
        Assert.Equal(body, screen[1, 2].StyleId);
        Assert.Equal(fill, screen[1, 19].StyleId);
        Assert.Equal(new Rune('h'), screen[1, 2].Value);
    }
}
