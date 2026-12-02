namespace Tools.Handlers.Tests.SessionToolMap;

/// <summary>
/// 后台事件观测（ADR 0172 / 0173）：计数必须能区分"选择继续等 / 显式停止 / 硬上限兜底 / 工具托管"
/// </summary>
public sealed class BackgroundEventMetricsTests {
    [Fact]
    public void Expired_Then_Natural_Exit_Counts_As_Continue() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow;
        map.Register(Info("bash:dotnet build", start));
        var before = BackgroundEventMetrics.Snapshot();

        map.CheckTimeouts(start.AddMinutes(6));
        map.Unregister("bash:dotnet build");

        var after = BackgroundEventMetrics.Snapshot();
        after.ExpiredPrompted.Should().Be(before.ExpiredPrompted + 1);
        after.DecidedContinue.Should().Be(before.DecidedContinue + 1, "进程在到期后自己跑完，就是主代理选择等的结果");
        after.DecidedStop.Should().Be(before.DecidedStop, "没有显式停止，不该记成停止");
    }

    [Fact]
    public void Expired_Then_Explicit_Stop_Counts_Once_As_Stop() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow;
        map.Register(Info("bash:dotnet build", start) with { BackgroundTaskId = "local_bash_1" });
        var before = BackgroundEventMetrics.Snapshot();

        map.CheckTimeouts(start.AddMinutes(6));
        map.MarkExplicitStop("local_bash_1");
        // 进程随后退出 — 条目已被摘除，不能再记一次"继续等"
        map.Unregister("bash:dotnet build");

        var after = BackgroundEventMetrics.Snapshot();
        after.DecidedStop.Should().Be(before.DecidedStop + 1);
        after.DecidedContinue.Should().Be(before.DecidedContinue, "同一件事不能被数成既停止又继续");
    }

    [Fact]
    public void Before_Expiry_Exit_Does_Not_Count_As_Continue() {
        var map = new Services.SystemActuator.SessionToolMap();
        var start = DateTime.UtcNow;
        map.Register(Info("bash:ls", start));
        var before = BackgroundEventMetrics.Snapshot();

        map.Unregister("bash:ls");

        BackgroundEventMetrics.Snapshot().DecidedContinue.Should().Be(before.DecidedContinue, "没到期就结束的命令与决策权无关");
    }

    [Fact]
    public void FormatLine_Contains_All_Eight_Counters() {
        foreach (var key in new[] { "expired=", "waited=", "stopped=", "cancelled=", "hard_killed=", "subagent_expired=", "tool_offloaded=", "tool_completed=" })
            BackgroundEventMetrics.FormatLine().Should().Contain(key);
    }

    /// <summary>托管与回灌各记一笔 — P5c 的"转后台率/回灌率"就以这两个数为分子</summary>
    [Fact]
    public void ToolTaskCounters_RecordOffloadAndCompletionSeparately() {
        var before = BackgroundEventMetrics.Snapshot();

        BackgroundEventMetrics.RecordToolTaskOffloaded("shell");
        BackgroundEventMetrics.RecordToolTaskCompleted();

        var after = BackgroundEventMetrics.Snapshot();
        after.ToolTaskOffloaded.Should().Be(before.ToolTaskOffloaded + 1);
        after.ToolTaskCompleted.Should().Be(before.ToolTaskCompleted + 1);
    }

    /// <summary>
    /// 按组要有分母：只有托管数时，"3 次托管"到底是"180 次调用里 3 次超预算"还是"3 次调用全超"分不出来，
    /// 而这两种情况对应完全相反的调参动作（不动 / 把预算抬上去）
    /// </summary>
    [Fact]
    public void GroupCounters_SeparateInvocationsFromOffloads() {
        var group = "unit_" + Guid.NewGuid().ToString("N")[..8];

        BackgroundEventMetrics.RecordToolInvocation(group);
        BackgroundEventMetrics.RecordToolInvocation(group);
        BackgroundEventMetrics.RecordToolInvocation(group);
        BackgroundEventMetrics.RecordToolTaskOffloaded(group);

        var usage = BackgroundEventMetrics.GroupsSnapshot().Should().ContainSingle(g => g.GroupId == group).Subject;
        usage.Invocations.Should().Be(3);
        usage.Offloaded.Should().Be(1);
        BackgroundEventMetrics.FormatGroupsLine().Should().Contain($"{group}=1/3");
    }

    /// <summary>未登记工具（MCP 外部工具）不能因为"没有组"就从比率里消失</summary>
    [Fact]
    public void Invocation_WithoutGroup_FallsUnderUngrouped() {
        var before = UsageOf(BackgroundEventMetrics.UngroupedGroupId).Invocations;

        BackgroundEventMetrics.RecordToolInvocation(null);

        UsageOf(BackgroundEventMetrics.UngroupedGroupId).Invocations.Should().Be(before + 1);
    }

    /// <summary>纯格式化：空数据给 <c>none</c>，多条按传入顺序拼 — 输出形状稳定，主代理不必区分"没有这行"和"这行是空的"</summary>
    [Fact]
    public void FormatGroups_RendersOffloadedOverInvocations() {
        BackgroundEventMetrics.FormatGroups([]).Should().Be("none");
        BackgroundEventMetrics.FormatGroups([
            new ToolGroupUsage("shell", 57, 3),
            new ToolGroupUsage("github", 40, 12),
        ]).Should().Be("shell=3/57 github=12/40");
    }


    private static ToolGroupUsage UsageOf(string groupId) =>
        BackgroundEventMetrics.GroupsSnapshot().FirstOrDefault(g => g.GroupId == groupId);

    /// <summary>构造一个尚未到期、kill 阈值 5 分钟的生命周期条目</summary>
    private static ToolLifecycleInfo Info(string toolName, DateTime start) => new(
        toolName,
        ProcessId: 0,
        StartTime: start,
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5));
}
