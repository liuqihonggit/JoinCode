namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK427 — 权限模式切换即时轻提示（Interaction.ModeSwitchToast）测试：
/// permission_mode_changed 实际变化时入队 footer 通知「权限模式 · 名称」；
/// 询问/全放行/无人值守走高优先级，计划/标准走中优先级；
/// 重复同模式、未知模式、通知槽未挂载、开关 0 时零通知零行为变化。
/// </summary>
public sealed class ModeSwitchToastTests
{
    private static ReplBridgeDriver CreateDriver(out ReplView view, out ReplNotifications notifications)
    {
        view = new ReplView();
        notifications = new ReplNotifications();
        notifications.Tick(0);
        view.Footer = view.Footer with { Notifications = notifications };
        var spinner = new SpinnerItem();
        var banner = new BannerItem("0.0.0", "占位模型", "API 按量计费", @"C:\placeholder");
        var driver = new ReplBridgeDriver(view, spinner, banner);
        view.Messages.Add(banner);
        view.Messages.Add(spinner);
        return driver;
    }

    /// <summary>Auto → Plan：footer 模式更新，入队中优先级「计划模式」提示。</summary>
    [Fact]
    public void AutoToPlan_EnqueuesMediumPriorityToast()
    {
        var driver = CreateDriver(out var view, out var notifications);

        driver.Apply(new BridgeEvent.PermissionModeChanged("plan"));

        Assert.Equal(PermissionMode.Plan, view.Footer.Mode);
        Assert.Equal("权限模式 · 计划模式", notifications.Current);
        Assert.Equal(NotificationPriority.Medium, notifications.CurrentPriority);
    }

    /// <summary>Plan → Bypass：高风险模式走高优先级「全放行」提示。</summary>
    [Fact]
    public void PlanToBypass_EnqueuesHighPriorityToast()
    {
        var driver = CreateDriver(out var view, out var notifications);
        driver.Apply(new BridgeEvent.PermissionModeChanged("plan"));
        // 前一条仍在显示：先清空队列再断言新条目（TASK428 起 High 可抢占 Medium 当前条目，
        // 此处 Clear 仅为聚焦断言首条 toast 的优先级与文案，不验证抢占状态机）
        notifications.Clear();

        driver.Apply(new BridgeEvent.PermissionModeChanged("bypass"));

        Assert.Equal(PermissionMode.Bypass, view.Footer.Mode);
        Assert.Equal("权限模式 · 全放行", notifications.Current);
        Assert.Equal(NotificationPriority.High, notifications.CurrentPriority);
    }

    /// <summary>相同模式重复事件：不 fold、不入队，当前通知保持 null。</summary>
    [Fact]
    public void RepeatedSameMode_DoesNotEnqueueToast()
    {
        var driver = CreateDriver(out var view, out var notifications);
        view.Footer = view.Footer with { Mode = PermissionMode.Plan };
        notifications.Clear();

        driver.Apply(new BridgeEvent.PermissionModeChanged("plan"));

        Assert.Null(notifications.Current);
        Assert.Equal(0, notifications.QueuedCount);
    }

    /// <summary>未知模式字符串：footer 模式保持原值，不入队通知。</summary>
    [Fact]
    public void UnknownMode_KeepsFooterModeAndSilent()
    {
        var driver = CreateDriver(out var view, out var notifications);
        view.Footer = view.Footer with { Mode = PermissionMode.Plan };

        driver.Apply(new BridgeEvent.PermissionModeChanged("teleport"));

        Assert.Equal(PermissionMode.Plan, view.Footer.Mode);
        Assert.Null(notifications.Current);
    }

    /// <summary>开关 0（环境变量覆盖）：footer 模式照常更新，零通知。</summary>
    [Fact]
    public void SwitchToastDisabled_DoesNotEnqueueNotification()
    {
        var previous = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_INTERACTION_MODESWITCHTOAST");
        try
        {
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_INTERACTION_MODESWITCHTOAST", "0");
            var driver = CreateDriver(out var view, out var notifications);

            driver.Apply(new BridgeEvent.PermissionModeChanged("plan"));

            Assert.Equal(PermissionMode.Plan, view.Footer.Mode);
            Assert.Null(notifications.Current);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_INTERACTION_MODESWITCHTOAST", previous);
        }
    }

    /// <summary>Plan → Auto：回标准模式，中优先级「标准模式」提示。</summary>
    [Fact]
    public void PlanToAuto_EnqueuesMediumPriorityStandardModeToast()
    {
        var driver = CreateDriver(out var view, out var notifications);
        driver.Apply(new BridgeEvent.PermissionModeChanged("plan"));
        notifications.Clear();

        driver.Apply(new BridgeEvent.PermissionModeChanged("auto"));

        Assert.Equal(PermissionMode.Auto, view.Footer.Mode);
        Assert.Equal("权限模式 · 标准模式", notifications.Current);
        Assert.Equal(NotificationPriority.Medium, notifications.CurrentPriority);
    }
}
