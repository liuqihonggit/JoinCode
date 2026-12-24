namespace JoinCode.Agents.Tests.Coordinator.Misc;

/// <summary>
/// 子代理到期交权（ADR 0172）— 越过阈值只提示主代理"仍在运行"，由主代理决定继续/暂停/终止，
/// 执行层不得自动终止
/// </summary>
public sealed class SubAgentExpiryTests {
    /// <summary>到期文案必须写明"仍在运行"并给出 subagent_control 的 pause/stop 两条路</summary>
    [Fact]
    public void Expired_Text_Should_Say_Still_Running_And_Offer_Control_Commands() {
        var text = JoinCode.Abstractions.Interfaces.BackgroundEventTexts.SubAgentExpired(
            AgentId.From("agent-7"), "重构解析器", TimeSpan.FromMinutes(15));

        text.Should().Contain("<subagent-expired agent_id=\"agent-7\">");
        text.Should().Contain("仍在运行", "说成已终止会诱导主代理重跑已完成的工作");
        text.Should().Contain("15m0s");
        text.Should().Contain("subagent_control action=\"stop\" id=\"agent-7\"");
        text.Should().Contain("subagent_control action=\"pause\" id=\"agent-7\"");
    }

    /// <summary>投递路径必须带独立原因并落到该会话；无唤醒器时静默返回 false</summary>
    [Fact]
    public async Task Notify_Should_Wake_Session_With_SubAgentExpired_Reason() {
        var waker = new Mock<JoinCode.Abstractions.Interfaces.IAgentWaker>();
        waker.Setup(w => w.WakeAsync(
                It.IsAny<SessionId>(),
                It.IsAny<JoinCode.Abstractions.Interfaces.WakeReason>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(JoinCode.Abstractions.Interfaces.WakeOutcome.RunningNoop);
        using var service = CreateService(waker.Object);

        var delivered = await service.NotifySubAgentExpiredAsync(AgentId.From("agent-7"), "重构解析器", SessionId.From("s-1"), TimeSpan.FromMinutes(15));

        delivered.Should().BeTrue();
        waker.Verify(w => w.WakeAsync(
            SessionId.From("s-1"),
            JoinCode.Abstractions.Interfaces.WakeReason.SubAgentExpired,
            It.Is<string>(t => t.Contains("agent-7")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>没有唤醒器（纯 CLI 非交互装配）时不能抛</summary>
    [Fact]
    public async Task Notify_Without_Waker_Returns_False() {
        using var service = CreateService(waker: null);

        var delivered = await service.NotifySubAgentExpiredAsync(AgentId.From("agent-7"), "重构解析器", SessionId.From("s-1"), TimeSpan.FromMinutes(15));

        delivered.Should().BeFalse();
    }

    /// <summary>阈值可配置但必须为正 — 0/负值退回默认，避免"立刻提示"变成噪声</summary>
    [Fact]
    public void Threshold_Should_Fall_Back_To_Default_When_NonPositive() {
        using var service = CreateService(waker: null);
        var original = service.SubAgentExpiryThreshold;

        service.SubAgentExpiryThreshold = TimeSpan.Zero;

        service.SubAgentExpiryThreshold.Should().Be(original, "非正阈值会退化为默认值");
        service.SubAgentExpiryThreshold.Should().BeGreaterThan(TimeSpan.Zero);
    }

    private static AgentServiceImpl CreateService(JoinCode.Abstractions.Interfaces.IAgentWaker? waker) {
        var lifecycle = new Mock<IAgentLifecycleManager>();
        var service = new AgentServiceImpl(
            lifecycle.Object,
            new Mock<JoinCode.Abstractions.Interfaces.IAgentDefinitionProvider>().Object,
            new Mock<JoinCode.Abstractions.Interfaces.IAgentRoleRegistry>().Object,
            new Infrastructure.Pipeline.MiddlewarePipeline<UnifiedSpawnContext>([]),
            new AgentServiceDependencies { AgentWaker = waker });
        return service;
    }
}
