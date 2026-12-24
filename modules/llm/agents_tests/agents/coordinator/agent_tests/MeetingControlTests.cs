namespace Llm.Agents.Tests.Coordinator;

/// <summary>
/// 会议成员换模型（MeetingControl.SetModelAsync）的协议校验边界。
/// <para>回归：装配时已接受的 provider（如模板里的 deepseek）在只换模型时不能被
/// 「未知 provider」挡住；只有显式切换协议时才按 ProtocolKind 白名单校验。</para>
/// </summary>
public sealed class MeetingControlTests {
    private static Mock<ITeamManager> ArrangeTeam(string provider) {
        var manager = new Mock<ITeamManager>();
        manager.Setup(m => m.GetTeamAsync(TeamId.From("team-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeamInfo {
                TeamId = TeamId.From("team-1"),
                TeamName = "边界测试会议",
                Members = [AgentId.From("alice")],
                MemberDetails = [
                    new TeamMemberInfo {
                        AgentId = AgentId.From("alice"),
                        Model = new ModelRef {
                            Provider = provider,
                            ModelId = "deepseek-chat",
                            Endpoint = "https://api.deepseek.com",
                            ApiKeyEnv = "DEEPSEEK_API_KEY",
                        },
                    },
                ],
            });
        manager.Setup(m => m.SetMemberModelAsync(TeamId.From("team-1"), AgentId.From("alice"), It.IsAny<ModelRef>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<TeamInfo?>.Ok(new TeamInfo { TeamId = TeamId.From("team-1"), TeamName = "边界测试会议" }));
        return manager;
    }

    [Fact]
    public async Task SetModel_ExistingVendorProvider_AllowsModelOnlyChange() {
        var manager = ArrangeTeam("deepseek");

        var outcome = await MeetingControl.SetModelAsync(
            manager.Object, TeamId.From("team-1"), AgentId.From("alice"), new MemberModelPatch { ModelId = "qwen-max" }, null);

        outcome.Success.Should().BeTrue("只换模型时应沿用装配时已接受的 provider=deepseek");
        manager.Verify(m => m.SetMemberModelAsync(
            TeamId.From("team-1"), AgentId.From("alice"),
            It.Is<ModelRef>(r => r.Provider == "deepseek" && r.ModelId == "qwen-max"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SetModel_InvalidEndpoint_RejectsBeforeSaving() {
        var manager = ArrangeTeam("deepseek");

        var outcome = await MeetingControl.SetModelAsync(
            manager.Object, TeamId.From("team-1"), AgentId.From("alice"),
            new MemberModelPatch { ModelId = "qwen-max", Endpoint = "not-a-url" }, null);

        outcome.Success.Should().BeFalse("非法端点不能先保存，等下一回合才炸");
        outcome.Error.Should().Contain("endpoint 非法");
        manager.Verify(m => m.SetMemberModelAsync(
            It.IsAny<TeamId>(), It.IsAny<AgentId>(), It.IsAny<ModelRef>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SetModel_ExplicitUnknownProvider_StillRejects() {
        var manager = ArrangeTeam("deepseek");

        var outcome = await MeetingControl.SetModelAsync(
            manager.Object, TeamId.From("team-1"), AgentId.From("alice"),
            new MemberModelPatch { ModelId = "qwen-max", Provider = "bogus" }, null);

        outcome.Success.Should().BeFalse();
        outcome.Error.Should().Contain("未知 provider: bogus");
        manager.Verify(m => m.SetMemberModelAsync(
            It.IsAny<TeamId>(), It.IsAny<AgentId>(), It.IsAny<ModelRef>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
