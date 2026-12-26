namespace Hands.Tests.ToolHandlers;

/// <summary>
/// 子代理默认后台 + 有界同步等待（ADR 0172 P4）—
/// 未显式指定 run_in_background 时必须后台启动、最多等一个预算；
/// 预算内跑完照旧把结果还给主代理，超时只交还句柄并等完成通知
/// </summary>
public sealed class AgentBackgroundSpawnMiddlewareTests {
    /// <summary>未指定时默认后台：必须按后台策略启动（Unattended + 拒绝交互工具）</summary>
    [Fact]
    public async Task Unspecified_RunInBackground_Should_Spawn_In_Background() {
        var harness = CreateSut(completed: true);
        harness.Sut.SyncWaitBudget = TimeSpan.FromSeconds(1);
        var context = CreateContext(runInBackground: null);
        var nextInvoked = false;

        await harness.Sut.InvokeAsync(context, (_, _) => { nextInvoked = true; return Task.CompletedTask; }, CancellationToken.None);

        harness.Spawns.Should().ContainSingle();
        var captured = harness.Spawns[0];
        captured.RunInBackground.Should().BeTrue("未指定时执行权应在后台");
        captured.PermissionMode.Should().Be(JoinCode.Abstractions.Security.PermissionMode.Unattended.ToValue());
        nextInvoked.Should().BeFalse("后台模式必须短路，不走前台流式执行");
    }

    /// <summary>预算内跑完 — 结果直接回给主代理，体验与前台一致</summary>
    [Fact]
    public async Task Completed_Within_Budget_Should_Return_Output() {
        var harness = CreateSut(completed: true);
        harness.Sut.SyncWaitBudget = TimeSpan.FromSeconds(1);
        var context = CreateContext(runInBackground: null);

        await harness.Sut.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        TextOf(context).Should().Contain("调研结果", "预算内完成时不该退化成只有句柄");
    }

    /// <summary>超出预算 — 只交还句柄，且不能把工具调用拖到子代理真正结束</summary>
    [Fact]
    public async Task Exceeding_Budget_Should_Return_Handle_Without_Blocking() {
        var harness = CreateSut(completed: false);
        harness.Sut.SyncWaitBudget = TimeSpan.FromMilliseconds(50);
        var context = CreateContext(runInBackground: null);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        await harness.Sut.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        stopwatch.Stop();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "超时后必须立刻交还句柄，不能空等子代理跑完");
        var text = TextOf(context);
        text.Should().Contain("async_launched");
        text.Should().Contain("ag-1", "主代理需要句柄才能查询/停止");
        text.Should().Contain("notified");
    }

    /// <summary>显式 run_in_background=false — 保持前台流式路径，中间件不自己 spawn</summary>
    [Fact]
    public async Task Explicit_Foreground_Should_Not_Spawn() {
        var harness = CreateSut(completed: true);
        var context = CreateContext(runInBackground: false);
        var nextInvoked = false;

        await harness.Sut.InvokeAsync(context, (_, _) => { nextInvoked = true; return Task.CompletedTask; }, CancellationToken.None);

        nextInvoked.Should().BeTrue("显式要求前台时交给后续流式中间件");
        harness.Spawns.Should().BeEmpty();
        var spawnOptions = context.SpawnOptions ?? throw new InvalidOperationException("前台路径必须把 spawnOptions 交给后续中间件");
        spawnOptions.RunInBackground.Should().BeFalse();
    }

    /// <summary>全前台子代理域（ADR 0253）：总开关打开时强制前台，连显式 run_in_background=true 也交后续流式中间件。</summary>
    [Fact]
    public async Task AllForeground_ForcesForeground_EvenWhenExplicitBackground() {
        var envName = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default
            .Flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.AllForeground)].Env;
        using var scope = EnvVarScope.Set(envName, "1");
        var harness = CreateSut(completed: true);
        var context = CreateContext(runInBackground: true);
        var nextInvoked = false;

        await harness.Sut.InvokeAsync(context, (_, _) => { nextInvoked = true; return Task.CompletedTask; }, CancellationToken.None);

        nextInvoked.Should().BeTrue("全前台子代理域应交给后续流式中间件同步执行");
        harness.Spawns.Should().BeEmpty("全前台下不得再走后台 spawn");
        var spawnOptions = context.SpawnOptions ?? throw new InvalidOperationException("全前台路径必须把 spawnOptions 交给后续中间件");
        spawnOptions.RunInBackground.Should().BeFalse();
    }

    /// <summary>默认后台不得顺手收窄工具域 — 只拒绝交互工具，否则 git 等父代理工具会凭空消失</summary>
    [Fact]
    public async Task Default_Background_Should_Not_Narrow_Tool_Set() {
        var harness = CreateSut(completed: true);
        harness.Sut.SyncWaitBudget = TimeSpan.FromSeconds(1);

        await harness.Sut.InvokeAsync(CreateContext(runInBackground: null), (_, _) => Task.CompletedTask, CancellationToken.None);

        var captured = harness.Spawns[0];
        captured.AllowedTools.Should().BeEmpty("默认后台不应把工具收敛成 async-agent 白名单");
        captured.DeniedTools.Should().Contain(
            JoinCode.Abstractions.Security.BackgroundExecutionPolicy.DeniedTools,
            "交互工具在后台没有宿主可回答，必须拒绝");
    }

    /// <summary>显式 run_in_background=true 仍走严格白名单（沿用既有 async agent 语义）</summary>
    [Fact]
    public async Task Explicit_Background_Should_Use_Strict_Whitelist() {
        var harness = CreateSut(completed: true);
        harness.Sut.SyncWaitBudget = TimeSpan.FromSeconds(1);

        await harness.Sut.InvokeAsync(CreateContext(runInBackground: true), (_, _) => Task.CompletedTask, CancellationToken.None);

        harness.Spawns[0].AllowedTools.Should().BeEquivalentTo(
            JoinCode.Abstractions.Security.BackgroundExecutionPolicy.AllowedTools);
    }

    /// <summary>
    /// 默认后台也必须即时发射 AgentStarted — 前台只做展示，面板得先看到这一行；
    /// 内部活动不回流，只交终态/通知（ADR 0172 P4）
    /// </summary>
    [Fact]
    public async Task Default_Background_Should_Emit_AgentStarted() {
        var harness = CreateSut(completed: false);
        harness.Sut.SyncWaitBudget = TimeSpan.FromMilliseconds(50);
        var channel = new JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel();
        using var scope = channel.EnterScope();

        await harness.Sut.InvokeAsync(CreateContext(runInBackground: null), (_, _) => Task.CompletedTask, CancellationToken.None);

        var drained = channel.TryDrain();
        drained.Should().ContainSingle("后台 spawn 只该补一条启动事件，不该夹带内部活动");
        drained[0].Type.Should().Be(JoinCode.Abstractions.LLM.Chat.ChatStreamEventType.AgentStarted);
        drained[0].AgentId.Should().Be(AgentId.From("ag-1"));
    }

    private static Harness CreateSut(bool completed) {
        var spawns = new List<JoinCode.Abstractions.Interfaces.AgentSpawnOptions>();
        var agentService = new Mock<JoinCode.Abstractions.Interfaces.IAgentService>();
        agentService.Setup(s => s.SpawnAgentAsync(It.IsAny<JoinCode.Abstractions.Interfaces.AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Callback<JoinCode.Abstractions.Interfaces.AgentSpawnOptions, CancellationToken>((options, _) => spawns.Add(options))
            .ReturnsAsync(new AgentInfo { Id = "ag-1", Description = "调研" });
        agentService.Setup(s => s.WaitForAgentAsync(AgentId.From("ag-1"), It.IsAny<CancellationToken>()))
            .Returns(completed
                ? Task.FromResult(new AgentResult { AgentId = AgentId.From("ag-1"), Success = true, Output = "调研结果" })
                : new TaskCompletionSource<AgentResult>().Task);
        return new Harness(new AgentBackgroundSpawnMiddleware(agentService.Object), spawns);
    }

    private static AgentToolContext CreateContext(bool? runInBackground) => new() {
        Description = "调研方案",
        Prompt = "调研任务提示词",
        SubagentRole = AgentRole.Executor,
        RunInBackground = runInBackground,
    };

    private static string TextOf(AgentToolContext context) {
        var result = context.Result ?? throw new InvalidOperationException("后台路径必须先产出工具结果");
        return result.Content[0].Text ?? string.Empty;
    }

    private sealed record Harness(AgentBackgroundSpawnMiddleware Sut, List<JoinCode.Abstractions.Interfaces.AgentSpawnOptions> Spawns);
}
