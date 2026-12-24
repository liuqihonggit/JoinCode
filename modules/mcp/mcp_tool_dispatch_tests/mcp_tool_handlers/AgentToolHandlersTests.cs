namespace Sync.Tests.ToolHandlers;

[SuppressMessage("FileSystemAbstraction", "JCC9001", Justification = "Agent 工具测试需直接访问文件系统验证 dry-run 状态文件")]

public class AgentToolHandlersTests {
    private readonly Mock<IAgentService> _agentService = new();
    private readonly Mock<IAgentService> _coordinator = new();
    private readonly AgentToolHandlers _handler;

    public AgentToolHandlersTests() {
        CleanupDryRunAgentFiles();
        SetupAgentServiceMock();
        SetupCoordinatorMock();

        // 构建空管道 — 测试非 CreateAgent 方法不需要中间件
        var pipeline = new MiddlewarePipeline<Tools.Handlers.AgentToolContext>([]);

        _handler = new AgentToolHandlers(pipeline, _agentService.Object, _coordinator.Object,
            NullLogger<AgentToolHandlers>.Instance, null);
    }

    private void SetupAgentServiceMock() {
        _agentService.Setup(x => x.SpawnAgentAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AgentSpawnOptions opt, CancellationToken _) => new JoinCode.Abstractions.Interfaces.AgentInfo {
                Id = Guid.NewGuid().ToString("N")[..8],
                Description = opt.Description,
                Role = AgentRole.Executor,
                Variant = opt.Variant,
                Status = opt.RunInBackground ? AgentStatus.Running : AgentStatus.Completed,
                IsolationMode = opt.IsolationMode,
                StartedAt = DateTime.UtcNow
            });

        _agentService.Setup(x => x.WaitForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentResult {
                AgentId = AgentId.From("test-agent"),
                Success = true,
                Output = "代理执行完成"
            });

        _agentService.Setup(x => x.GetAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AgentId id, CancellationToken _) => id == AgentId.From("nonexistent") ? null : new JoinCode.Abstractions.Interfaces.AgentInfo {
                Id = id.Value,
                Description = "测试代理",
                Status = AgentStatus.Running
            });

        _agentService.Setup(x => x.StopAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _agentService.Setup(x => x.GetAvailableAgentTypesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AgentTypeInfo>
            {
                new() { Name = "general", Description = "通用代理" },
                new() { Name = "code-explorer", Description = "代码探索代理" }
            });
    }

    private void SetupCoordinatorMock() {
        _coordinator.Setup(x => x.GetRunningAgentsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RunningAgentInfo>
            {
                new()
                {
                    Id = "agent-1",
                    Description = "正在修复bug",
                    Role = AgentRole.Executor,
                    Variant = ExecutorVariant.Code,
                    StartedAt = DateTime.UtcNow,
                    State = AgentStatus.Running
                },
                new()
                {
                    Id = "agent-2",
                    Description = "正在分析代码",
                    Role = AgentRole.Executor,
                    Variant = ExecutorVariant.Search,
                    StartedAt = DateTime.UtcNow.AddMinutes(-5),
                    State = AgentStatus.Running
                }
            });
    }

    [Fact]
    public async Task AgentListAsync_ReturnsRunningAgents() {
        var result = await _handler.AgentListAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.IsError);
        var text = result.GetTextContent();
        Assert.Contains("agent-1", text);
        Assert.Contains("agent-2", text);
        Assert.Contains("正在修复bug", text);
    }

    [Fact]
    public async Task AgentListAsync_NoCoordinator_ReturnsError() {
        var pipeline = new MiddlewarePipeline<Tools.Handlers.AgentToolContext>([]);
        var handler = new AgentToolHandlers(pipeline, _agentService.Object, coordinator: null,
            NullLogger<AgentToolHandlers>.Instance, null);

        var result = await handler.AgentListAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.IsError);
        Assert.Contains("\"type\":\"execution_failed\"", result.GetTextContent());
    }

    [Fact]
    public async Task AgentListAsync_EmptyList_ReturnsNoAgentsMessage() {
        _coordinator.Setup(x => x.GetRunningAgentsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RunningAgentInfo>());

        var result = await _handler.AgentListAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.IsError);
        Assert.Contains("没有正在运行", result.GetTextContent());
    }

    [Fact]
    public async Task ForwardUserInputAsync_ValidInput_ReturnsSuccess() {
        _agentService.Setup(x => x.ForwardUserInputToAgentAsync(AgentId.From("agent-1"), "hello", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await _handler.ForwardUserInputAsync("agent-1", "hello", CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.IsError);
        Assert.Contains("agent-1", result.GetTextContent());
    }

    [Fact]
    public async Task ForwardUserInputAsync_EmptyAgentId_ReturnsError() {
        var result = await _handler.ForwardUserInputAsync("", "hello", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.IsError);
        Assert.Contains("agentId", result.GetTextContent());
    }

    [Fact]
    public async Task ForwardUserInputAsync_EmptyUserInput_ReturnsError() {
        var result = await _handler.ForwardUserInputAsync("agent-1", "", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.IsError);
        Assert.Contains("userInput", result.GetTextContent());
    }

    [Fact]
    public async Task ForwardUserInputAsync_ForwardFails_ReturnsError() {
        _agentService.Setup(x => x.ForwardUserInputToAgentAsync(AgentId.From("nonexistent"), "hello", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await _handler.ForwardUserInputAsync("nonexistent", "hello", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.IsError);
        Assert.Contains("nonexistent", result.GetTextContent());
    }

    /// <summary>
    /// 清理 E2E 测试残留的 dry-run agent 文件，避免单元测试隔离失败
    /// </summary>
    private static void CleanupDryRunAgentFiles() {
        var agentDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".jcc", "agents");
        if (!Directory.Exists(agentDir))
            return;
        foreach (var file in Directory.EnumerateFiles(agentDir, "*.json")) {
            try { File.Delete(file); } catch (IOException ex) { System.Diagnostics.Trace.WriteLine($"Failed to delete {file}: {ex.Message}"); }
        }
    }
}