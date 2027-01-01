namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 footer/statusline 测试 — 上下文用量块条（开关开 + 有数据才占行；告警在位退让；窄宽退化纯百分比）、
/// 通知分级视觉（Immediate error ⚠ / High warning ✦ / Medium dim 无前缀）、
/// statusline 新模板变量（{cwd}/{branch}/{context}/{context_used} 替换/空值/未知保留）。
/// </summary>
public sealed class FooterStatus418Tests
{
    // ---- 上下文用量块条 ----

    [Fact]
    public void ContextMeter_ShowsBarAndPercent_WhenDataPresent()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { ContextUsedPercent = 60 };

        Assert.Equal(2, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 1, 0, 60);
        Assert.Contains("██████░░░░", row);
        Assert.Contains("60%", row);
    }

    [Fact]
    public void ContextMeter_HiddenWithoutData_SingleRow()
    {
        var footer = new FooterBar();

        Assert.Equal(1, footer.MeasureHeight(new FooterState()));
    }

    [Fact]
    public void ContextMeter_HiddenWhenWarningActive()
    {
        var footer = new FooterBar();
        var state = new FooterState
        {
            ContextUsedPercent = 60,
            ContextWarning = "上下文不足 (25%) · 运行 /compact",
            ContextWarningLevel = ContextAlertLevel.Warning,
        };

        // 告警行占一行，块条退让避免两份上下文信息同屏 → 高度 2
        Assert.Equal(2, footer.MeasureHeight(state));
    }

    [Fact]
    public void ContextMeter_NarrowWidth_DegradesToPercentText()
    {
        using var screen = new Screen(cols: 12, rows: 2);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 12, 2), Theme.Dark, new FooterState { ContextUsedPercent = 60 });

        var row = RowText.Of(screen, 1, 0, 12);
        Assert.Contains("60%", row);
        Assert.DoesNotContain("█", row);
    }

    [Fact]
    public void ContextMeter_HighUsage_ErrorColor()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { ContextUsedPercent = 95 });

        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
        // 整条 10 格 + 空格 + "95%" = 14 列，右对齐起点 col 46（首格填充色）
        Assert.Equal(error, screen[1, 46].StyleId);
    }

    // ---- 通知分级视觉 ----

    [Fact]
    public void Notification_Immediate_ErrorColorWithWarningPrefix()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("紧急通知", NotificationPriority.Immediate);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { Notifications = notifications });

        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
        var text = "⚠ 紧急通知";
        var width = RuneWidth.OfText(text);
        Assert.Equal(text, RowText.Of(screen, 1, 60 - width, width));
        Assert.Equal(error, screen[1, 60 - width].StyleId);
    }

    [Fact]
    public void Notification_High_WarningColorWithStarPrefix()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("高优通知", NotificationPriority.High);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { Notifications = notifications });

        var warning = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Warning });
        var text = "✦ 高优通知";
        var width = RuneWidth.OfText(text);
        Assert.Equal(text, RowText.Of(screen, 1, 60 - width, width));
        Assert.Equal(warning, screen[1, 60 - width].StyleId);
    }

    [Fact]
    public void Notification_Medium_StaysDimWithoutPrefix()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("普通通知");
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { Notifications = notifications });

        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var text = "普通通知";
        var width = RuneWidth.OfText(text);
        Assert.Equal(text, RowText.Of(screen, 1, 60 - width, width));
        Assert.Equal(dim, screen[1, 60 - width].StyleId);
    }

    // ---- statusline 新模板变量 ----

    [Fact]
    public void Render_NewVariables_Replaced()
    {
        var result = StatusLineTemplateRenderer.Render(
            "{cwd} {branch} {context} {context_used}",
            model: null, tokens: null, mode: null, time: null,
            cwd: @"D:\project", branch: "main", context: "58%", contextUsed: "42%");

        Assert.Equal(@"D:\project main 58% 42%", result);
    }

    [Fact]
    public void Render_NewVariables_NullToEmpty()
    {
        var result = StatusLineTemplateRenderer.Render(
            "[{cwd}][{branch}][{context}][{context_used}]",
            model: null, tokens: null, mode: null, time: null);

        Assert.Equal("[][][][]", result);
    }

    [Fact]
    public void Render_UnknownVariable_KeptAsIs_WithNewOnes()
    {
        var result = StatusLineTemplateRenderer.Render(
            "{cwd} {unknown}",
            model: null, tokens: null, mode: null, time: null, cwd: "app");

        Assert.Equal("app {unknown}", result);
    }
}
