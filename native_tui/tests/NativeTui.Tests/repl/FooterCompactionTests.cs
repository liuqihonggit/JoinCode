namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 P2-8 页脚收敛测试：上下文 meter 块条/百分比与会话费用合并到同一常驻行（右对齐），
/// 120 列可读、60 列退化不破版、超窄屏安全降级；配置引导/动态 toast 浮层不占常驻行；
/// LoginGate 静态未登录提示保持独立常驻行语义。
/// </summary>
public sealed class FooterCompactionTests
{
    [Fact]
    public void MeterAndCost_MergeOnSingleRow_WideScreen()
    {
        using var screen = new Screen(cols: 120, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { ContextUsedPercent = 60, SessionCostUsd = 0.1001m };

        Assert.Equal(2, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 120, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 1, 0, 120);
        Assert.Contains("██████░░░░", row);
        Assert.Contains("60%", row);
        Assert.Contains("费用 $0.1001", row);
    }

    [Fact]
    public void MeterOnly_WhenCostNotReported()
    {
        using var screen = new Screen(cols: 80, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { ContextUsedPercent = 35 };

        footer.Render(screen, new Rect(0, 0, 80, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 1, 0, 80);
        Assert.Contains("35%", row);
        Assert.DoesNotContain("费用", row);
    }

    [Fact]
    public void CostOnly_WhenMeterHiddenByContextWarning()
    {
        using var screen = new Screen(cols: 80, rows: 3);
        var footer = new FooterBar();
        var state = new FooterState
        {
            ContextUsedPercent = 60,
            SessionCostUsd = 0.1001m,
            ContextWarning = "上下文不足 (20%) · 运行 /compact",
            ContextWarningLevel = ContextAlertLevel.Warning,
        };

        // 告警常驻行 + 费用单独行（块条退让，避免两份上下文信息同屏；费用随块条退让口径保留）
        Assert.Equal(3, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark, state);

        Assert.Contains("上下文不足 (20%) · 运行 /compact", RowText.Of(screen, 1, 0, 80));
        // 块条不可见：告警行不出现块条；费用在合并行（行 2）单独成行
        Assert.DoesNotContain("█", RowText.Of(screen, 1, 0, 80));
        Assert.Contains("费用 $0.1001", RowText.Of(screen, 2, 0, 80));
    }

    [Fact]
    public void Narrow60_MergedRowFitsWithoutOverflow()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { ContextUsedPercent = 60, SessionCostUsd = 0.1001m };

        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 1, 0, 60);
        Assert.Contains("60%", row);
        Assert.Contains("费用 $0.1001", row);
        // 不覆盖左侧模式行：模式串在行 0，合并行在行 1
        Assert.DoesNotContain("60%", RowText.Of(screen, 0, 0, 60));
    }

    [Fact]
    public void UltraNarrow_DegradesToPercentOnly()
    {
        using var screen = new Screen(cols: 12, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { ContextUsedPercent = 60, SessionCostUsd = 0.1001m };

        footer.Render(screen, new Rect(0, 0, 12, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 1, 0, 12);
        Assert.Contains("60%", row);
        Assert.DoesNotContain("█", row);
        Assert.DoesNotContain("费用", row);
    }

    [Fact]
    public void IdleDefault_TwoResidentRows_ToastDoesNotAddThird()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("已复制");
        var footer = new FooterBar();
        var state = new FooterState { ContextUsedPercent = 60, SessionCostUsd = 0.1001m, Notifications = notifications };

        // 模式行 + 块条/费用合并行 = 2 常驻行；动态 toast 浮层不增行
        Assert.Equal(2, footer.MeasureHeight(state));

        notifications.Tick(8_000);
        Assert.Equal(2, footer.MeasureHeight(state));
    }

    [Fact]
    public void LoginError_KeepsResidentRow_NarrowScreen()
    {
        var footer = new FooterBar();
        var state = new FooterState
        {
            LoginError = "未登录 · 运行 /login",
            ContextUsedPercent = 60,
            SessionCostUsd = 0.1001m,
        };

        // 窄屏：模式行 + LoginError 独立行 + 块条/费用合并行 = 3 行
        Assert.Equal(3, footer.MeasureHeight(state, cols: 60));
        // 宽屏：LoginError 右对齐同行，不增行
        Assert.Equal(2, footer.MeasureHeight(state, cols: 100));
    }

    [Fact]
    public void ConfigHint_StaysOverlay_NoResidentRow()
    {
        var footer = new FooterBar();
        var state = new FooterState
        {
            Notification = "配置 /config · 配置地图 /config guide",
            ContextUsedPercent = 60,
            SessionCostUsd = 0.1001m,
        };

        // 配置引导浮层叠加模式行，块条/费用合并行仍只占 1 行 → 总计 2 常驻行
        Assert.Equal(2, footer.MeasureHeight(state));

        using var screen = new Screen(cols: 110, rows: 2);
        footer.Render(screen, new Rect(0, 0, 110, 2), Theme.Dark, state);
        Assert.Contains("配置 /config", RowText.Of(screen, 0, 0, 110));
    }
}
