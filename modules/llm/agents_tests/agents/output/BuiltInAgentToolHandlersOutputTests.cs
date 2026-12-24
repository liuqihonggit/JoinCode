// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace Core.Agents;


public sealed class BuiltInAgentToolHandlersOutputTests {
    private static Mock<IFileSystem> CreateFsMock() {
        var fsMock = new Mock<IFileSystem>();
        fsMock.Setup(x => x.GetCurrentDirectory()).Returns("X:\\tmp");
        fsMock.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(true);
        fsMock.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
              .Returns(Task.CompletedTask);
        return fsMock;
    }

    private static async Task<(BuiltInAgentToolHandlers handler, Mock<IAgentService> svc)> CreateWithTruncator(AgentId agentId, bool success, string output) {
        var svcMock = new Mock<IAgentService>();
        svcMock.Setup(x => x.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new JoinCode.Abstractions.Interfaces.AgentInfo { Id = agentId.Value, Description = "test" });
        svcMock.Setup(x => x.WaitForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new AgentResult { AgentId = agentId, Success = success, Output = output });

        var roleMock = new Mock<IAgentRoleRegistry>();
        var fsMock = CreateFsMock();
        await using var truncator = new SubAgentOutputTruncator(fsMock.Object, NullLogger<SubAgentOutputTruncator>.Instance, new WorkflowConfig(), "X:\\tmp\\subagent");
        var handler = new BuiltInAgentToolHandlers(svcMock.Object, roleMock.Object, NullLogger<BuiltInAgentToolHandlers>.Instance, null, truncator);
        return (handler, svcMock);
    }

    private static async Task<(BuiltInAgentToolHandlers handler, Mock<IAgentService> svc, Mock<ISubAgentSummaryClient> summaryMock)> CreateWithSummary(
        AgentId agentId, bool success, string output,
        SubAgentConfig? subAgentConfig = null) {
        var svcMock = new Mock<IAgentService>();
        svcMock.Setup(x => x.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new JoinCode.Abstractions.Interfaces.AgentInfo { Id = agentId.Value, Description = "test" });
        svcMock.Setup(x => x.WaitForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new AgentResult { AgentId = agentId, Success = success, Output = output });

        var roleMock = new Mock<IAgentRoleRegistry>();
        var fsMock = CreateFsMock();
        await using var truncator = new SubAgentOutputTruncator(fsMock.Object, NullLogger<SubAgentOutputTruncator>.Instance, new WorkflowConfig(), "X:\\tmp\\subagent");
        var summaryClientMock = new Mock<ISubAgentSummaryClient>();
        await using var summaryGenerator = new SubAgentSummaryGenerator(summaryClientMock.Object, subAgentConfig?.Summary, NullLogger<SubAgentSummaryGenerator>.Instance);
        var handler = new BuiltInAgentToolHandlers(svcMock.Object, roleMock.Object, NullLogger<BuiltInAgentToolHandlers>.Instance, null, truncator, summaryGenerator, subAgentConfig);
        return (handler, svcMock, summaryClientMock);
    }

    [Fact]
    public async Task PlanAgentAsync_SmallOutput_WrappedInXml_NoArchive() {
        var (handler, _) = await CreateWithTruncator(AgentId.From("agent-small"), true, "计划完成");

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("<task ");
        result.GetFirstText().Should().Contain("<task_result>");
        result.GetFirstText().Should().Contain("计划完成");
        result.GetFirstText().Should().NotContain("read 查看");
    }

    [Fact]
    public async Task PlanAgentAsync_HugeOutput_ArchivedPointer_NoCrash() {
        var big = new string('x', 300_000);
        var (handler, _) = await CreateWithTruncator(AgentId.From("agent-big"), true, big);

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("read 查看");
        result.GetFirstText().Should().NotContain(big);
    }

    [Fact]
    public async Task PlanAgentAsync_NoTruncator_ReturnsRawOutput() {
        var svcMock = new Mock<IAgentService>();
        svcMock.Setup(x => x.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new JoinCode.Abstractions.Interfaces.AgentInfo { Id = "raw", Description = "t" });
        svcMock.Setup(x => x.WaitForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new AgentResult { AgentId = AgentId.From("raw"), Success = true, Output = "raw output" });
        var roleMock = new Mock<IAgentRoleRegistry>();
        await using var handler = new BuiltInAgentToolHandlers(svcMock.Object, roleMock.Object, null, null, null);

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Be("raw output");
    }

    [Fact]
    public async Task ExploreAgentAsync_HugeOutput_ArchivedPointer_NoCrash() {
        var big = new string('y', 300_000);
        var (handler, _) = await CreateWithTruncator(AgentId.From("agent-explore"), true, big);

        var result = await handler.ExploreAgentAsync("src/");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("read 查看");
    }

    [Fact]
    public async Task PlanAgentAsync_MediumOutput_L2SummarySuccess_PlaceSummary() {
        var config = new SubAgentConfig { FallbackOutputTokenBudget = 100, Summary = new SubAgentSummaryConfig { Auto = true } };
        var big = new string('x', 400 * 4);
        var (handler, _, summaryMock) = await CreateWithSummary(AgentId.From("agent-med"), true, big, config);
        var summaryText = new string('s', 50 * 4);
        summaryMock
            .Setup(c => c.SummarizeAsync(It.IsAny<string>(), It.IsAny<AgentId>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(summaryText);

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("<task ");
        result.GetFirstText().Should().Contain(summaryText);
        result.GetFirstText().Should().NotContain("read 查看");
    }

    [Fact]
    public async Task PlanAgentAsync_MediumOutput_L2Failed_FallbackToL3Archive() {
        var config = new SubAgentConfig { FallbackOutputTokenBudget = 100, Summary = new SubAgentSummaryConfig { Auto = true, MaxRetries = 0 } };
        var big = new string('x', 400 * 4);
        var (handler, _, summaryMock) = await CreateWithSummary(AgentId.From("agent-fail"), true, big, config);
        summaryMock
            .Setup(c => c.SummarizeAsync(It.IsAny<string>(), It.IsAny<AgentId>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("read 查看");
    }

    [Fact]
    public async Task PlanAgentAsync_L2Disabled_FallbackToL3Archive() {
        var config = new SubAgentConfig { FallbackOutputTokenBudget = 100, Summary = new SubAgentSummaryConfig { Auto = false } };
        var big = new string('x', 400 * 4);
        var (handler, _, summaryMock) = await CreateWithSummary(AgentId.From("agent-disabled"), true, big, config);

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("read 查看");
        summaryMock.Verify(c => c.SummarizeAsync(It.IsAny<string>(), It.IsAny<AgentId>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PlanAgentAsync_SmallOutput_WithSummaryGenerator_PlaceOriginal() {
        var config = new SubAgentConfig { FallbackOutputTokenBudget = 100, Summary = new SubAgentSummaryConfig { Auto = true } };
        var (handler, _, summaryMock) = await CreateWithSummary(AgentId.From("agent-small-l2"), true, "小输出", config);

        var result = await handler.PlanAgentAsync("目标");

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().Contain("小输出");
        result.GetFirstText().Should().NotContain("read 查看");
        summaryMock.Verify(c => c.SummarizeAsync(It.IsAny<string>(), It.IsAny<AgentId>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}