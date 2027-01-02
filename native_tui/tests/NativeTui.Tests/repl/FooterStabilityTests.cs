namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 P0-1 页脚浮层稳定性测试：动态通知 ReplNotifications.Current 与静态
/// FooterState.Notification 为浮层槽（模式行右侧），不参与 MeasureHeight — toast 出现/消失
/// footer 高度、输入框顶边框、footer 基线保持不变；常驻告警/TokenWarning/后台计数行不受通知
/// 生命周期影响。P2-9 附加：reduced-motion 渲染一致性（同状态多帧 / 降动效开关切换输出一致，
/// 无闪烁/位移/位移残影）。
/// </summary>
public sealed class FooterStabilityTests
{
    [Fact]
    public void MeasureHeight_Unchanged_WhenToastAppearsAndExpires()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        var footer = new FooterBar();
        var state = new FooterState { Notifications = notifications };

        Assert.Equal(1, footer.MeasureHeight(state));

        notifications.Enqueue("已切换计划模式");
        Assert.Equal(1, footer.MeasureHeight(state));

        notifications.Tick(8_000);
        Assert.Equal(1, footer.MeasureHeight(state));
    }

    [Fact]
    public void StaticHint_DoesNotAddResidentRow()
    {
        var footer = new FooterBar();
        var withHint = new FooterState { Notification = "配置 /config · 配置地图 /config guide" };
        var withoutHint = new FooterState();

        Assert.Equal(footer.MeasureHeight(withoutHint), footer.MeasureHeight(withHint));
        Assert.Equal(1, footer.MeasureHeight(withHint));
    }

    [Fact]
    public void Toast_RendersOnModeRow_ResidentRowsBelowStayBlank()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("已切换计划模式");
        var footer = new FooterBar();
        var state = new FooterState { Notifications = notifications };
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);

        // 浮层槽 = 模式行（行 0）；帧高 1，常驻行区不产生任何写入
        Assert.Contains("已切换计划模式", RowText.Of(screen, 0, 0, 60));
    }

    [Fact]
    public void ToastOverlay_DoesNotPushResidentContextWarningRow()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("动态反馈");
        var footer = new FooterBar();
        var state = new FooterState
        {
            Notifications = notifications,
            ContextWarning = "上下文告急 (5%)",
            ContextWarningLevel = ContextAlertLevel.Critical,
        };

        Assert.Equal(2, footer.MeasureHeight(state));
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        // 动态反馈浮层在模式行；告警常驻行（行 1）不被通知挤压
        Assert.Contains("动态反馈", RowText.Of(screen, 0, 0, 60));
        Assert.Contains("上下文告急 (5%)", RowText.Of(screen, 1, 0, 60));
    }

    [Fact]
    public void StaticHint_AndToast_ShareOverlaySlot_DynamicWins()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("动态反馈");
        var footer = new FooterBar();
        var state = new FooterState { Notification = "静态配置引导", Notifications = notifications };
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);

        Assert.Contains("动态反馈", RowText.Of(screen, 0, 0, 60));
        Assert.DoesNotContain("静态配置引导", RowText.Of(screen, 0, 0, 60));
    }

    /// <summary>P2-9：reduced-motion 一致性 — 同状态连续两帧输出逐格一致（无闪烁/位移）；
    /// 且降动效开关开/关两侧输出一致（FooterBar 无内置动效，静态浮层本帧即稳态）。</summary>
    [Fact]
    public void ReducedMotion_RendersIdenticalAcrossFramesAndMotionSwitch()
    {
        var envName = TuiParams.EnvNameOf("Motion.ReducedMotion");
        var previous = Environment.GetEnvironmentVariable(envName);
        try
        {
            Environment.SetEnvironmentVariable(envName, "1");
            using var first = new Screen(cols: 80, rows: 3);
            using var second = new Screen(cols: 80, rows: 3);
            var footer = new FooterBar();
            var state = new FooterState
            {
                Mode = PermissionMode.Plan,
                AgentsHint = "← agents",
                Notification = "◐ 中等 · /effort",
                ContextWarning = "上下文不足 (20%) · 运行 /compact",
                ContextWarningLevel = ContextAlertLevel.Warning,
                SessionCostUsd = 0.1001m,
                ContextUsedPercent = 60,
            };
            footer.Render(first, new Rect(0, 0, 80, 2), Theme.Dark, state);
            footer.Render(second, new Rect(0, 0, 80, 2), Theme.Dark, state);

            AssertSameGrid(first, second);

            // 开关切换（现状回退）再渲一帧，输出仍一致
            Environment.SetEnvironmentVariable(envName, "0");
            using var third = new Screen(cols: 80, rows: 3);
            footer.Render(third, new Rect(0, 0, 80, 2), Theme.Dark, state);
            AssertSameGrid(first, third);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    private static void AssertSameGrid(Screen a, Screen b)
    {
        Assert.Equal(a.Rows, b.Rows);
        Assert.Equal(a.Cols, b.Cols);
        for (var row = 0; row < a.Rows; row++)
        {
            for (var col = 0; col < a.Cols; col++)
            {
                var left = a[row, col];
                var right = b[row, col];
                Assert.Equal(left.Value.Value, right.Value.Value);
                Assert.Equal(left.StyleId, right.StyleId);
            }
        }
    }
}
