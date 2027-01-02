namespace NativeTui.Tests.Repl;

/// <summary>
/// FooterBar 动态源消费测试 — TASK428 P0-1：动态通知 ReplNotifications.Current 与静态
/// FooterState.Notification 为浮层槽（模式行右侧右对齐），不参与 MeasureHeight；常驻右侧行
/// 自上而下：StatusLine &gt; ContextWarning &gt; 块条+费用合并行 &gt; TokenWarning（Ok dim / Low
/// warning 琥珀）&gt; 后台任务计数，各自成行并行显示。通知瞬态（到期 Tick 清除）只影响浮层槽内容，
/// footer 高度/输入框位置在 toast 出现与消失时保持不变。
/// </summary>
public sealed class FooterBarDynamicTests
{
    [Fact]
    public void Notifications_Current_OverlaySlotRightAlignedDim()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("已切换计划模式");
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Notifications = notifications });

        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        // 7 汉字 14 列 → 右对齐 col 46（Right=60），浮层槽 = 模式行（行 0）
        Assert.Equal("已切换计划模式", RowText.Of(screen, 0, 46, 14));
        Assert.Equal(dim, screen[0, 46].StyleId);
    }

    [Fact]
    public void Notifications_AndStatic_ShareOverlaySlot_DynamicWins()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("动态通知");
        var footer = new FooterBar();
        var state = new FooterState { Notification = "静态通知", Notifications = notifications };

        // TASK428 P0-1 — 两源同槽（浮层）：动态通知在位时静态退让；高度不随通知增加
        Assert.Equal(1, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);

        Assert.Contains("动态通知", RowText.Of(screen, 0, 0, 60));
        Assert.DoesNotContain("静态通知", RowText.Of(screen, 0, 0, 60));
    }

    [Fact]
    public void Notifications_Expiry_FallsBackToStatic()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("动态通知");
        var footer = new FooterBar();
        var state = new FooterState { Notification = "静态通知", Notifications = notifications };

        notifications.Tick(8_000);
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);

        // 动态通知到期清除 → 静态通知接管浮层槽（模式行）
        Assert.DoesNotContain("动态通知", RowText.Of(screen, 0, 0, 60));
        Assert.Contains("静态通知", RowText.Of(screen, 0, 0, 60));
    }

    [Fact]
    public void StaticNotification_Fallback_WithoutQueue()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        var state = new FooterState { Notification = "◐ medium · /effort" };
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);

        // 无队列接线 → 既有静态通知语义不变（回归保护），渲染在模式行右侧浮层槽
        Assert.Equal("◐ medium · /effort", RowText.Of(screen, 0, 42, 18));
    }

    /// <summary>常驻区两源 — 后台任务运行中计数 + 会话累计费用各占一行（右对齐）；费用并入块条+费用
    /// 合并行（无块条数据时费用单独成行）；MeasureHeight 随常驻活跃来源数联动。
    /// 费用格式与 /cost 同口径（&lt;$0.5 四位小数 / ≥$0.5 两位小数）。</summary>
    [Fact]
    public void BackgroundCountAndSessionCost_DistinctResidentRows()
    {
        using var screen = new Screen(cols: 60, rows: 3);
        var footer = new FooterBar();
        var state = new FooterState { BackgroundRunningCount = 2, SessionCostUsd = 0.0123m };

        Assert.Equal(3, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 60, 3), Theme.Dark, state);

        // 费用并入块条+费用合并行（无块条数据 → 费用单独成行，优先级高于后台任务计数行）
        Assert.Contains("费用 $0.0123", RowText.Of(screen, 1, 0, 60));
        Assert.Contains("后台任务 2 个运行中", RowText.Of(screen, 2, 0, 60));
        Assert.Equal("$1.50", FooterState.FormatCost(1.5m));
        Assert.Equal("$0.50", FooterState.FormatCost(0.5m));
        Assert.Equal("$0.4999", FooterState.FormatCost(0.4999m));
    }

    [Fact]
    public void Tokens_OkWarning_Row2Dim()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var tokens = new TokenUsageTracker();
        // 170k（Ok 带内）："15% 直到自动压缩" = 4 ASCII + 6 汉字 = 16 列 → col 44
        tokens.RecordUsage(0, 0, 170_000, 200_000);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { Tokens = tokens });

        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal("15% 直到自动压缩", RowText.Of(screen, 1, 44, 16));
        Assert.Equal(dim, screen[1, 44].StyleId);
    }

    [Fact]
    public void Tokens_LowWarning_Row2WarningColor()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var tokens = new TokenUsageTracker();
        tokens.RecordUsage(0, 0, 187_000, 200_000);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { Tokens = tokens });

        var warning = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Warning });
        Assert.Contains("上下文不足 (7%) · 运行 /compact", RowText.Of(screen, 1, 0, 60));
        var width = RuneWidth.OfText("上下文不足 (7%) · 运行 /compact");
        Assert.Equal(warning, screen[1, 60 - width].StyleId);
    }

    [Fact]
    public void Tokens_NoneWarning_SingleRow()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var tokens = new TokenUsageTracker();
        tokens.RecordUsage(0, 0, 50_000, 200_000);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState { Tokens = tokens });

        // 剩余充足 → 无警告 → 行 2 空（高度 1）
        Assert.Equal(string.Empty, RowText.Of(screen, 1, 0, 60).TrimEnd());
        Assert.Equal(1, footer.MeasureHeight(new FooterState { Tokens = tokens }));
    }

    /// <summary>TASK428 P0-1：动态通知生命周期不改变 MeasureHeight — toast 出现/消失 footer 高度恒定，
    /// 输入框顶边框与 footer 基线不动。</summary>
    [Fact]
    public void MeasureHeight_NotificationLifecycle_DoesNotChangeHeight()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("通知");
        var footer = new FooterBar();
        var state = new FooterState { Notifications = notifications };

        Assert.Equal(1, footer.MeasureHeight(state));
        notifications.Tick(8_000);
        Assert.Equal(1, footer.MeasureHeight(state));
    }

    [Fact]
    public void MeasureHeight_TracksTokenWarning()
    {
        var footer = new FooterBar();
        var tokens = new TokenUsageTracker();

        // 无用量 → None → 1 行；越线 → 2 行
        Assert.Equal(1, footer.MeasureHeight(new FooterState { Tokens = tokens }));
        tokens.RecordUsage(0, 0, 190_000, 200_000);
        Assert.Equal(2, footer.MeasureHeight(new FooterState { Tokens = tokens }));
    }

    [Fact]
    public void AllSources_StackInPriorityOrder()
    {
        // TASK069 N2 — 常驻五源去浮层后：StatusLine / ContextWarning / 块条+费用行 / TokenWarning
        // 自上而下按优先级；动态通知浮层槽占模式行，静态通知退让。
        using var screen = new Screen(cols: 60, rows: 5);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("动态通知");
        var tokens = new TokenUsageTracker();
        tokens.RecordUsage(0, 0, 190_000, 200_000);
        var footer = new FooterBar();
        var state = new FooterState
        {
            StatusLine = "状态行",
            ContextWarning = "上下文告急 (5%)",
            ContextWarningLevel = ContextAlertLevel.Critical,
            Notifications = notifications,
            Notification = "静态通知",
            Tokens = tokens,
        };

        Assert.Equal(4, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 60, 5), Theme.Dark, state);

        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
        Assert.Contains("动态通知", RowText.Of(screen, 0, 0, 60));
        Assert.Contains("状态行", RowText.Of(screen, 1, 0, 60));
        Assert.Contains("上下文告急 (5%)", RowText.Of(screen, 2, 0, 60));
        Assert.Equal(error, screen[2, 60 - 15].StyleId);
        Assert.Equal(tokens.Warning.Text, RowText.Of(screen, 3, 0, 60).TrimStart());
        Assert.DoesNotContain("静态通知", RowText.Of(screen, 0, 0, 60));
    }

    [Fact]
    public void EmptyStringSource_DoesNotOccupyRow()
    {
        var footer = new FooterBar();

        Assert.Equal(1, footer.MeasureHeight(new FooterState { Notification = string.Empty, StatusLine = string.Empty }));
    }

    [Fact]
    public void NarrowWithLoginError_OverlaySlotStaysOnModeRow()
    {
        using var screen = new Screen(cols: 60, rows: 3);
        var footer = new FooterBar();
        var state = new FooterState { LoginError = "未登录 · 运行 /login", Notification = "静态通知" };

        // 窄屏 LoginError 独立行（+1）；静态通知浮层槽留在模式行，不追加常驻行
        Assert.Equal(2, footer.MeasureHeight(state, cols: 60));
        footer.Render(screen, new Rect(0, 0, 60, 3), Theme.Dark, state);

        Assert.Contains("静态通知", RowText.Of(screen, 0, 0, 60));
        Assert.Contains("未登录", RowText.Of(screen, 1, 0, 60));
    }

    [Fact]
    public void ScrollHint_ReplacesShortcutHint_NoExtraRow()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        var state = new FooterState { ScrollHint = ReplView.ScrollAwayHint, Notification = "静态通知" };

        Assert.Equal(1, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);

        var row = RowText.Of(screen, 0, 0, 60);
        Assert.Contains(ReplView.ScrollAwayHint, row);
        Assert.DoesNotContain("? 查看快捷键", row);
        Assert.Contains("静态通知", RowText.Of(screen, 0, 0, 60));
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal(dim, screen[0, 2].StyleId);
    }

    [Fact]
    public void BashMode_ReplacesAutoShortcutHint()
    {
        using var screen = new Screen(cols: 80, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { InputMode = InputMode.Bash };
        footer.Render(screen, new Rect(0, 0, 80, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 0, 0, 80);
        Assert.Contains("! bash 模式 · Enter 执行 · Esc 返回", row);
        Assert.DoesNotContain("? 查看快捷键", row);
    }

    [Fact]
    public void BashMode_WithPermissionMode_ShowsBashSuffix()
    {
        using var screen = new Screen(cols: 80, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { Mode = PermissionMode.Plan, InputMode = InputMode.Bash, AgentsHint = "← agents" };
        footer.Render(screen, new Rect(0, 0, 80, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 0, 0, 80);
        Assert.Contains("计划模式 已开启", row);
        Assert.Contains("! bash 模式", row);
        Assert.DoesNotContain("← agents", row);
    }

    [Fact]
    public void BashMode_ModalDialogActive_HidesBashHint()
    {
        using var screen = new Screen(cols: 80, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { InputMode = InputMode.Bash, ModalDialogActive = true };
        footer.Render(screen, new Rect(0, 0, 80, 2), Theme.Dark, state);

        Assert.DoesNotContain("bash", RowText.Of(screen, 0, 0, 80));
    }

    [Fact]
    public void ModalDialogActive_HidesEscInterruptHint()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { Busy = true, ModalDialogActive = true };
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        Assert.DoesNotContain("esc 打断", RowText.Of(screen, 0, 0, 60));
    }

    [Fact]
    public void ModalDialogActive_NonAutoMode_HidesEscInterruptButKeepsModeLabel()
    {
        using var screen = new Screen(cols: 80, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { Mode = PermissionMode.Plan, Busy = true, ModalDialogActive = true };
        footer.Render(screen, new Rect(0, 0, 80, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 0, 0, 80);
        Assert.Contains("计划模式 已开启", row);
        Assert.DoesNotContain("esc 打断", row);
    }
}
