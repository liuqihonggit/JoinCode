namespace Agents.Tests.Coordinator;

/// <summary>
/// MeetingAssembler 单元测试 — 锁住两条「先失败、不留下半成品」的装配纪律。
/// <para>这两条都是真机踩出来的：开关关闭时先建团队再报错会留下孤儿团队；同名复用会静默改写别人的历史账本。
/// 测试用 Mock&lt;ITeamManager&gt; 断言「失败路径根本没调 CreateTeamAsync」，而不只是断言返回失败。</para>
/// </summary>
public sealed class MeetingAssemblerTests {
    private static MeetingConfig CreateConfig(string name = "评审会", string mode = "free_chat") => new() {
        MeetingName = name,
        SpeakingMode = mode,
        BudgetUsd = 5m,
        Waterline = 3,
        Members = [
            new MeetingMemberConfig {
                Id = "alice",
                Role = "moderator",
                Model = "deepseek-chat",
                Provider = "openai-compatible",
                Endpoint = "http://127.0.0.1:8001/v1",
                ApiKeyEnv = "ALICE_API_KEY",
            },
            new MeetingMemberConfig {
                Id = "bob",
                Role = "member",
                Model = "glm-5",
                Provider = "openai-compatible",
                Endpoint = "http://127.0.0.1:8002/v1",
                ApiKeyEnv = "BOB_API_KEY",
            },
        ],
    };

    [Fact]
    public async Task Assemble_RoundRobinDisabled_FailsBeforeCreatingTeam() {
        // 开关预检必须发生在建团队之前：否则用户看到「模式未启用」，同时库里多了一个孤儿团队。
        var manager = new Mock<ITeamManager>();
        var original = Environment.GetEnvironmentVariable("JCC_TEAM_ROUND_ROBIN");
        try {
            Environment.SetEnvironmentVariable("JCC_TEAM_ROUND_ROBIN", "0");

            var result = await MeetingAssembler.AssembleAsync(manager.Object, CreateConfig(mode: "round_robin"), "unit-test");

            result.Success.Should().BeFalse();
            result.Error.Should().Contain("轮盘辩论模式未启用");
            result.Hints.Should().NotBeEmpty("失败要给出可执行的下一步，而不是只说一句不行");
            manager.Verify(
                m => m.CreateTeamAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()),
                Times.Never,
                "开关关闭时不得留下孤儿团队");
        } finally {
            Environment.SetEnvironmentVariable("JCC_TEAM_ROUND_ROBIN", original);
        }
    }

    [Fact]
    public async Task Assemble_NameConflict_DoesNotReuseOrRecreate() {
        // 同名会议：复用会改写历史账本，重建会丢历史 —— 两条都不能替用户决定，必须让他选。
        var manager = new Mock<ITeamManager>();
        manager
            .Setup(m => m.GetTeamByNameAsync("评审会", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeamInfo { TeamId = TeamId.From("team_0001"), TeamName = "评审会" });

        var result = await MeetingAssembler.AssembleAsync(manager.Object, CreateConfig(), "unit-test");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("已被团队 team_0001 占用");
        result.Hints.Should().Contain(hint => hint.Contains("/room topup"), "处置建议要是用户能照抄的命令");
        result.Hints.Should().Contain(hint => hint.Contains("/room model"));
        manager.Verify(
            m => m.CreateTeamAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Assemble_NoMembers_Fails() {
        var manager = new Mock<ITeamManager>();
        var config = CreateConfig();
        config.Members.Clear();

        var result = await MeetingAssembler.AssembleAsync(manager.Object, config, "unit-test");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("缺少会议名称或成员");
        manager.Verify(
            m => m.CreateTeamAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("round_robin", SpeakingMode.RoundRobin)]
    [InlineData("debate", SpeakingMode.RoundRobin)]
    [InlineData("free_chat", SpeakingMode.FreeChat)]
    [InlineData("free", SpeakingMode.FreeChat)]
    public void TryParseSpeakingMode_AcceptsAliases(string raw, SpeakingMode expected) {
        MeetingAssembler.TryParseSpeakingMode(raw, out var mode).Should().BeTrue();
        mode.Should().Be(expected);
    }

    [Fact]
    public void TryParseSpeakingMode_UnknownValue_ReturnsFalse() {
        // 未知值返回 false 让调用方显式决定：装配器当前降级成自由聊天，但不再假装「解析成功」。
        MeetingAssembler.TryParseSpeakingMode("whatever", out _).Should().BeFalse();
    }
}
