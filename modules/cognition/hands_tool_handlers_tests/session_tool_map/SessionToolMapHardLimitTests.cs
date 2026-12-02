namespace Tools.Handlers.Tests.SessionToolMap;

/// <summary>
/// 硬上限二次确认与续期（ADR 0172）：越过硬上限先问一次，宽限期后才兜底终止；续期能救回来
/// <para>ADR 0175：硬上限与宽限期都按活跃时长，睡眠不产生"刚醒就该杀"。</para>
/// </summary>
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
        retry.ToKill.Should().BeEmpty("未送达主代理时执行层不得静默处决（ADR 0175）");
        retry.ToWarn.Should().ContainSingle("宽限期后应重试投递");

        map.MarkHardLimitDelivery(retry.ToWarn[0], ToolNoticeReceipt.Delivered);
        clock.AdvanceBy(map.GracePeriod + TimeSpan.FromSeconds(1));
        map.CheckHardLimits().ToKill.Should().ContainSingle("确认送达后宽限期过完才允许兜底终止");
    }

    [Fact]
    public void Sleep_After_Hard_Limit_Warning_Does_Not_Kill_On_Wake() {
        // 睡前已经发过硬上限提醒，睡 3h 唤醒——旧口径会在唤醒首 tick 直接杀（ADR 0175 要防的就是这个）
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

        var info = map.Get("bash:dotnet build") ?? throw new InvalidOperationException("条目应仍在 map 中");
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

        map.TryExtend("local_bash_missing", 999_999, TimeSpan.FromMinutes(10)).Should().BeFalse();
    }

    /// <summary>构造一个已越过硬上限、且已发出到期事件的条目</summary>
    private static ToolLifecycleInfo Entry() => new(
        "bash:dotnet build",
        ProcessId: 4321,
        StartTime: DateTime.UtcNow.AddMinutes(-31),
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5));
}
