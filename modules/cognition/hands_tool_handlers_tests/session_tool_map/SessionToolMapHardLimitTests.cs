namespace Tools.Handlers.Tests.SessionToolMap;

/// <summary>
/// 硬上限二次确认与续期（ADR 0172）：越过硬上限先问一次，宽限期后才兜底终止；续期能救回来
/// </summary>
public sealed class SessionToolMapHardLimitTests {
    [Fact]
    public void CheckHardLimits_First_Crossing_Warns_Once_And_Does_Not_Kill() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow.AddMinutes(-31);
        map.Register(Entry(start));
        map.CheckTimeouts(DateTime.UtcNow); // 先把"到期"标记写上

        var first = map.CheckHardLimits(DateTime.UtcNow);
        first.ToWarn.Should().ContainSingle();
        first.ToKill.Should().BeEmpty("二次确认阶段还没到，不能直接杀");

        var second = map.CheckHardLimits(DateTime.UtcNow);
        second.ToWarn.Should().BeEmpty("同一条只提醒一次");
        second.ToKill.Should().BeEmpty();
    }

    [Fact]
    public void CheckHardLimits_After_GracePeriod_Returns_Kill() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow.AddMinutes(-31);
        var now = DateTime.UtcNow;
        map.Register(Entry(start));
        map.CheckTimeouts(now);
        map.CheckHardLimits(now);

        var later = map.CheckHardLimits(now + map.GracePeriod + TimeSpan.FromSeconds(1));

        later.ToKill.Should().ContainSingle("提醒过且宽限期已过，才允许兜底终止");
    }

    [Fact]
    public void TryExtend_Postpones_Hard_Deadline_And_Suppresses_Warning() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow.AddMinutes(-31);
        var now = DateTime.UtcNow;
        map.Register(Entry(start));
        map.CheckTimeouts(now);

        map.TryExtend(null, 4321, TimeSpan.FromMinutes(10)).Should().BeTrue();

        var info = map.Get("bash:dotnet build") ?? throw new InvalidOperationException("条目应仍在 map 中");
        map.EffectiveHardDeadline(info).Should().Be(start.AddMinutes(40), "续期后截止时刻必须后移");
        map.CheckHardLimits(now).ToWarn.Should().BeEmpty("续期过的任务不该再被硬上限牵扯");
    }

    [Fact]
    public void TryExtend_Clears_Warned_Flag_So_Next_Cycle_Asks_Again() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow.AddMinutes(-31);
        var now = DateTime.UtcNow;
        map.Register(Entry(start));
        map.CheckTimeouts(now);
        map.CheckHardLimits(now); // 已提醒

        map.TryExtend(null, 4321, TimeSpan.FromMinutes(10));

        var check = map.CheckHardLimits(now + map.GracePeriod + TimeSpan.FromSeconds(1));
        check.ToKill.Should().BeEmpty("续期后应该重新走一轮确认，而不是沿用旧的终止判定");
    }

    [Fact]
    public void TryExtend_Unknown_Target_Returns_False() {
        var map = new Services.SystemActuator.SessionToolMap();

        map.TryExtend("local_bash_missing", 999_999, TimeSpan.FromMinutes(10)).Should().BeFalse();
    }

    /// <summary>构造一个已越过硬上限、且已发出到期事件的条目</summary>
    private static ToolLifecycleInfo Entry(DateTime start) => new(
        "bash:dotnet build",
        ProcessId: 4321,
        StartTime: start,
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5));
}
