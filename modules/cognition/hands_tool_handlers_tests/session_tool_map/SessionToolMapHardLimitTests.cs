namespace Tools.Handlers.Tests.SessionToolMap;

/// <summary>
/// 硬上限二次确认与续期（ADR 0172）：越过硬上限先问一次，宽限期后才兜底终止；续期能救回来
/// <para>ADR 0177：硬上限与宽限期都按活跃时长，睡眠不产生"刚醒就该杀"。</para>
/// </summary>
[Collection("BackgroundEventMetrics")]
public sealed class SessionToolMapHardLimitTests {
    [Fact]
    public void CheckHardLimits_First_Crossing_Warns_Once_And_Does_Not_Kill() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts(); // 先把"到期"标记写上

        var first = map.CheckHardLimits();
        first.ToWarn.Should().ContainSingle();
        first.ToKill.Should().BeEmpty("二次确认阶段还没到，不能直接杀");

        var second = map.CheckHardLimits();
        second.ToWarn.Should().BeEmpty("同一条只提醒一次");
        second.ToKill.Should().BeEmpty();
    }

    [Fact]
    public void CheckHardLimits_After_GracePeriod_Returns_Kill() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();
        var warn = map.CheckHardLimits();
        warn.ToWarn.Should().ContainSingle();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Delivered);

        clock.AdvanceBy(map.GracePeriod + TimeSpan.FromSeconds(1));
        var later = map.CheckHardLimits();

        later.ToKill.Should().ContainSingle("提醒过且宽限期已过，才允许兜底终止");
    }

    [Fact]
    public void Undelivered_HardLimit_Warning_Never_Kills_And_Retries_After_Grace() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();

        var warn = map.CheckHardLimits();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Undeliverable);

        clock.AdvanceBy(map.GracePeriod + TimeSpan.FromSeconds(1));
        var retry = map.CheckHardLimits();
        retry.ToKill.Should().BeEmpty("未送达主代理时执行层不得静默处决（ADR 0177）");
        retry.ToWarn.Should().ContainSingle("宽限期后应重试投递");

        map.MarkHardLimitDelivery(retry.ToWarn[0], ToolNoticeReceipt.Delivered);
        clock.AdvanceBy(map.GracePeriod + TimeSpan.FromSeconds(1));
        map.CheckHardLimits().ToKill.Should().ContainSingle("确认送达后宽限期过完才允许兜底终止");
    }

    [Fact]
    public void Sleep_After_Hard_Limit_Warning_Does_Not_Kill_On_Wake() {
        // 睡前已经发过硬上限提醒，睡 3h 唤醒——旧口径会在唤醒首 tick 直接杀（ADR 0177 要防的就是这个）
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();
        var warn = map.CheckHardLimits();
        warn.ToWarn.Should().ContainSingle();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Delivered);

        clock.SimulateSuspend(TimeSpan.FromHours(3));
        map.CheckHardLimits().ToKill.Should().BeEmpty("睡眠不消耗决策宽限，唤醒不等于到期");

        clock.AdvanceBy(map.GracePeriod + TimeSpan.FromSeconds(1));
        map.CheckHardLimits().ToKill.Should().ContainSingle("活跃宽限真的过完才允许兜底终止");
    }

    [Fact]
    public void TryExtend_Postpones_Hard_Limit_And_Suppresses_Warning() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();

        map.TryExtend(null, 4321, TimeSpan.FromMinutes(10)).Should().BeTrue();

        var info = map.Get("bash:dotnet_build") ?? throw new InvalidOperationException("条目应仍在 map 中");
        map.EffectiveHardLimit(info).Should().Be(TimeSpan.FromMinutes(40), "续期后活跃上限必须后移");
        map.CheckHardLimits().ToWarn.Should().BeEmpty("续期过的任务不该再被硬上限牵扯");
    }

    [Fact]
    public void TryExtend_Clears_Warned_Flag_So_Next_Cycle_Asks_Again() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();
        var warn = map.CheckHardLimits(); // 已提醒
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Delivered);

        map.TryExtend(null, 4321, TimeSpan.FromMinutes(10));

        clock.AdvanceBy(map.GracePeriod + TimeSpan.FromSeconds(1));
        var check = map.CheckHardLimits();
        check.ToKill.Should().BeEmpty("续期后应该重新走一轮确认，而不是沿用旧的终止判定");
    }

    [Fact]
    public void TryExtend_Unknown_Target_Returns_False() {
        var map = new Services.SystemActuator.SessionToolMap();

        map.TryExtend(TaskId.From("local_bash_missing"), 999_999, TimeSpan.FromMinutes(10)).Should().BeFalse();
    }

    [Fact]
    public void Undelivered_Beyond_Fallback_Window_Kills_And_Is_Counted_Separately() {
        // "绝不静默处决"若没有上界，会话已关/无唤醒目标时进程会一直跑到机器重启 —— 防卡死反而成了卡死源
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock) {
            UndeliveredFallback = TimeSpan.FromMinutes(10),
        };
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();

        var warn = map.CheckHardLimits();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Undeliverable);

        var beforeCount = JoinCode.Abstractions.Interfaces.BackgroundEventMetrics.Snapshot().HardKilledUndelivered;
        clock.AdvanceBy(TimeSpan.FromMinutes(11));
        var result = map.CheckHardLimits();

        result.ToKillUndelivered.Should().ContainSingle("通道坏掉超过兜底窗口，必须留资源上界");
        result.ToKillUndelivered[0].DecisionDelivered.Should().BeFalse("兜底条目必须是\"没送达过\"的，送达的走 ToKill");
        result.ToWarn.Should().BeEmpty("已经进入兜底判定，不该再重复投递");
        result.ToKill.Should().BeEmpty("没送达过，不能走\"决策后到期\"那条路径");
        // 独立计数 hard_killed_undelivered 由监控循环在真正处决时记（CheckHardLimits 只判定，不执行）
        JoinCode.Abstractions.Interfaces.BackgroundEventMetrics.Snapshot().HardKilledUndelivered
            .Should().Be(beforeCount, "纯判定不该产生处决计数 —— 否则每个 tick 都会重复记一次");
    }

    [Fact]
    public void Delivered_Warning_Never_Takes_Undelivered_Fallback_Path() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock) {
            UndeliveredFallback = TimeSpan.FromMinutes(10),
        };
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();

        var warn = map.CheckHardLimits();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Delivered);

        clock.AdvanceBy(TimeSpan.FromMinutes(30));
        var result = map.CheckHardLimits();

        result.ToKillUndelivered.Should().BeEmpty("送达过的提醒不该被当成通道故障");
        result.ToKill.Should().ContainSingle("送达后按正常宽限处决");
    }

    [Fact]
    public void Undelivered_Fallback_Is_Not_Consumed_By_Sleep() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock) {
            UndeliveredFallback = TimeSpan.FromMinutes(10),
        };
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();
        var warn = map.CheckHardLimits();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Undeliverable);

        clock.SimulateSuspend(TimeSpan.FromHours(5));
        map.CheckHardLimits().ToKillUndelivered.Should().BeEmpty("睡 5 小时不等于通道坏了 5 小时");

        clock.AdvanceBy(TimeSpan.FromMinutes(11));
        map.CheckHardLimits().ToKillUndelivered.Should().ContainSingle("窗口按活跃时长累计");
    }

    [Fact]
    public void TryExtend_Resets_Undelivered_Window() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock) {
            UndeliveredFallback = TimeSpan.FromMinutes(10),
        };
        map.Register(Entry());
        clock.AdvanceBy(TimeSpan.FromMinutes(31));
        map.CheckTimeouts();
        var warn = map.CheckHardLimits();
        map.MarkHardLimitDelivery(warn.ToWarn[0], ToolNoticeReceipt.Undeliverable);

        map.TryExtend(null, 4321, TimeSpan.FromMinutes(60)).Should().BeTrue();
        clock.AdvanceBy(TimeSpan.FromMinutes(11));

        map.CheckHardLimits().ToKillUndelivered.Should().BeEmpty("续期是显式决定，要重新开始未送达计时");
    }

    /// <summary>构造一个已越过硬上限、且已发出到期事件的条目</summary>
    private static ToolLifecycleInfo Entry() => new(
        ToolName.Parse("bash:dotnet_build"),
        ProcessId: 4321,
        StartTime: DateTime.UtcNow.AddMinutes(-31),
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5));
}
