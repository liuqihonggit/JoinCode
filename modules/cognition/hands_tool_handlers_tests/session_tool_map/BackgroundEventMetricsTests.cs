namespace Tools.Handlers.Tests.SessionToolMap;

/// <summary>
/// 后台事件观测（ADR 0172 / 0173）：计数必须能区分"选择继续等 / 显式停止 / 硬上限兜底 / 工具托管"
/// </summary>
[Collection("BackgroundEventMetrics")]
public sealed class BackgroundEventMetricsTests {
    [Fact]
    public void Expired_Then_Natural_Exit_Counts_As_Continue() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        var start = DateTime.UtcNow;
        map.Register(Info("bash:dotnet_build", start));
        var before = BackgroundEventMetrics.Snapshot();

        clock.AdvanceBy(TimeSpan.FromMinutes(6));
        map.CheckTimeouts();
        map.Unregister("bash:dotnet_build");

        var after = BackgroundEventMetrics.Snapshot();
        after.ExpiredPrompted.Should().Be(before.ExpiredPrompted + 1);
        after.DecidedContinue.Should().Be(before.DecidedContinue + 1, "进程在到期后自己跑完，就是主代理选择等的结果");
        after.DecidedStop.Should().Be(before.DecidedStop, "没有显式停止，不该记成停止");
    }

    [Fact]
    public void Expired_Then_Explicit_Stop_Counts_Once_As_Stop() {
        var clock = new Hands.ToolHandlers.Tests.ManualActiveRuntimeClock();
        var map = new Services.SystemActuator.SessionToolMap(null, clock);
        var start = DateTime.UtcNow;
        map.Register(Info("bash:dotnet_build", start) with { BackgroundTaskId = TaskId.From("local_bash_1") });
        var before = BackgroundEventMetrics.Snapshot();

        clock.AdvanceBy(TimeSpan.FromMinutes(6));
        map.CheckTimeouts();
        map.MarkExplicitStop(TaskId.From("local_bash_1"));
        // 进程随后退出 — 条目已被摘除，不能再记一次"继续等"
        map.Unregister("bash:dotnet_build");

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
    public void FormatLine_Contains_All_Ten_Counters() {
        foreach (var key in new[] { "expired=", "waited=", "stopped=", "cancelled=", "hard_killed=", "subagent_expired=", "tool_offloaded=", "tool_completed=", "suspend_gaps=", "expired_suppressed_by_suspend=", "transient_retry=", "transient_retry_ok=", "transient_retry_exhausted=" })
            BackgroundEventMetrics.FormatLine().Should().Contain(key);
    }

    /// <summary>托管瞬态重试三计数（DSG066）：排定重试 / 重试后成功 / 耗尽各自记一笔。</summary>
    [Fact]
    public void TransientRetryCounters_RecordSeparately() {
        var before = BackgroundEventMetrics.Snapshot();

        BackgroundEventMetrics.RecordTransientRetry();
        BackgroundEventMetrics.RecordTransientRetrySucceeded();
        BackgroundEventMetrics.RecordTransientRetryExhausted();

        var after = BackgroundEventMetrics.Snapshot();
        after.TransientRetry.Should().Be(before.TransientRetry + 1);
        after.TransientRetrySucceeded.Should().Be(before.TransientRetrySucceeded + 1);
        after.TransientRetryExhausted.Should().Be(before.TransientRetryExhausted + 1);
    }

    /// <summary>托管与回灌各记一笔 — P5c 的"转后台率/回灌率"就以这两个数为分子</summary>
    [Fact]
    public void ToolTaskCounters_RecordOffloadAndCompletionSeparately() {
        var before = BackgroundEventMetrics.Snapshot();

        BackgroundEventMetrics.RecordToolTaskOffloaded();
        BackgroundEventMetrics.RecordToolTaskCompleted();

        var after = BackgroundEventMetrics.Snapshot();
        after.ToolTaskOffloaded.Should().Be(before.ToolTaskOffloaded + 1);
        after.ToolTaskCompleted.Should().Be(before.ToolTaskCompleted + 1);
    }

    /// <summary>
    /// 按组要有分母：只有超预算数时，"3 次超预算"到底是"180 次预算内调用里 3 次"还是"3 次全超"分不出来，
    /// 而这两种情况对应完全相反的调参动作（不动 / 把预算抬上去）
    /// </summary>
    [Fact]
    public void GroupCounters_SeparateBudgetedCallsFromOverBudget() {
        var group = "unit_" + Guid.NewGuid().ToString("N")[..8];

        BackgroundEventMetrics.RecordBudgetedCall(group);
        BackgroundEventMetrics.RecordBudgetedCall(group);
        BackgroundEventMetrics.RecordBudgetedCall(group);
        BackgroundEventMetrics.RecordBudgetExceeded(group);

        var usage = BackgroundEventMetrics.GroupsSnapshot().Should().ContainSingle(g => g.GroupId == group).Subject;
        usage.BudgetedCalls.Should().Be(3);
        usage.OverBudget.Should().Be(1);
        BackgroundEventMetrics.FormatGroupsLine().Should().Contain($"{group}=1/3");
    }

    /// <summary>
    /// backend 的托管不能进按组分子 —— 它起即后台、与预算无关。
    /// 一旦算进来，该组会以 1/0 出现（或把 backend 的固定 100% 伪装成"预算偏紧"），
    /// 而调参者会据此把一个从不等预算的组当成预算不够。
    /// </summary>
    [Fact]
    public void BackendOffload_DoesNotCreateGroupRow() {
        var group = "be_" + Guid.NewGuid().ToString("N")[..8];

        BackgroundEventMetrics.RecordToolTaskOffloaded();

        BackgroundEventMetrics.GroupsSnapshot().Should().NotContain(g => g.GroupId == group,
            "全局托管计数不该凭空造出一个组行");
        BackgroundEventMetrics.FormatGroupsLine().Should().NotContain($"{group}=");
    }

    /// <summary>未登记工具（MCP 外部工具）不能因为"没有组"就从比率里消失</summary>
    [Fact]
    public void BudgetedCall_WithoutGroup_FallsUnderUngrouped() {
        var before = UsageOf(BackgroundEventMetrics.UngroupedGroupId).BudgetedCalls;

        BackgroundEventMetrics.RecordBudgetedCall(null);

        UsageOf(BackgroundEventMetrics.UngroupedGroupId).BudgetedCalls.Should().Be(before + 1);
    }

    /// <summary>纯格式化：空数据给 <c>none</c>，多条按传入顺序拼 — 输出形状稳定，主代理不必区分"没有这行"和"这行是空的"</summary>
    [Fact]
    public void FormatGroups_RendersOverBudgetOverBudgetedCalls() {
        BackgroundEventMetrics.FormatGroups([]).Should().Be("none");
        BackgroundEventMetrics.FormatGroups([
            new ToolGroupUsage("shell", 57, 3),
            new ToolGroupUsage("github", 40, 12),
        ]).Should().Be("shell=3/57 github=12/40");
    }

    /// <summary>
    /// 平均前台等待必须能读出来：<c>0/200</c> 既可能是预算宽松，也可能是每次贴着预算线等到 59 秒 ——
    /// 前者该下调、后者该上调，光看比率会把两件事做成同一个动作。
    /// </summary>
    [Fact]
    public void FormatGroups_ShowsAverageWaitPerBudgetedCall() {
        BackgroundEventMetrics.FormatGroups([
            new ToolGroupUsage("shell", 4, 0, WaitedMs: 40_000),
            new ToolGroupUsage("github", 2, 1, WaitedMs: 60_000),
        ]).Should().Be("shell=0/4 avg=10.0s github=1/2 avg=30.0s");

        // 没记过等待（旧数据 / 只数次数）时不硬编 avg=0，否则会被读成"零等待，预算可以砍到 0"
        BackgroundEventMetrics.FormatGroups([new ToolGroupUsage("legacy", 5, 1)])
            .Should().Be("legacy=1/5");
    }

    /// <summary>等待与次数成对累加 — 分子分母错位时平均值会滑到别的量纲上</summary>
    [Fact]
    public void BudgetWait_AccumulatesAgainstItsOwnCallCount() {
        var group = "wait_" + Guid.NewGuid().ToString("N")[..8];

        BackgroundEventMetrics.RecordBudgetedCall(group);
        BackgroundEventMetrics.RecordBudgetWait(group, TimeSpan.FromSeconds(2));
        BackgroundEventMetrics.RecordBudgetedCall(group);
        BackgroundEventMetrics.RecordBudgetWait(group, TimeSpan.FromSeconds(4));

        var usage = UsageOf(group);
        usage.BudgetedCalls.Should().Be(2);
        usage.WaitedMs.Should().Be(6_000);
        BackgroundEventMetrics.FormatGroupsLine().Should().Contain($"{group}=0/2 avg=3.0s");
    }


    private static ToolGroupUsage UsageOf(string groupId) =>
        BackgroundEventMetrics.GroupsSnapshot().FirstOrDefault(g => g.GroupId == groupId);

    /// <summary>构造一个尚未到期、kill 阈值 5 分钟的生命周期条目</summary>
    private static ToolLifecycleInfo Info(string toolName, DateTime start) => new(
        ToolName.Parse(toolName),
        ProcessId: 0,
        StartTime: start,
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5));
}
