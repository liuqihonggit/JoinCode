namespace Mcp.Tests;

/// <summary>
/// MCP 长时任务跟随测试 — 对齐 Claude Code MCP tasks：
/// 任务结果识别（result.task.taskId / pollInterval）、状态读取、轮询到 completed 后取 tasks/result、
/// failed / cancelled / JSON-RPC 错误 / 超时返回错误结果。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class McpTaskFollowTests {
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static JsonRpcResponse Ok(string text) => new() { Result = Json(text) };

    [Fact]
    public void TryReadTaskId_TaskResult_ReturnsId() {
        McpClient.McpTaskFollow.TryReadTaskId(Json("""{"task":{"taskId":"t-1","status":"working"}}""")).Should().Be("t-1");
    }

    [Fact]
    public void TryReadTaskId_PlainResultOrMissingId_ReturnsNull() {
        McpClient.McpTaskFollow.TryReadTaskId(Json("""{"content":[{"type":"text","text":"ok"}]}""")).Should().BeNull();
        McpClient.McpTaskFollow.TryReadTaskId(Json("""{"task":{"status":"working"}}""")).Should().BeNull();
        McpClient.McpTaskFollow.TryReadTaskId(null).Should().BeNull();
    }

    [Fact]
    public void ReadPollIntervalMs_ValidAndInvalidValues() {
        McpClient.McpTaskFollow.ReadPollIntervalMs(Json("""{"task":{"taskId":"t","pollInterval":250}}"""), 1000).Should().Be(250);
        McpClient.McpTaskFollow.ReadPollIntervalMs(Json("""{"task":{"taskId":"t"}}"""), 1000).Should().Be(1000);
        McpClient.McpTaskFollow.ReadPollIntervalMs(Json("""{"task":{"pollInterval":-5}}"""), 1000).Should().Be(1000);
        McpClient.McpTaskFollow.ReadPollIntervalMs(Json("""{"task":{"pollInterval":999999}}"""), 1000).Should().Be(60000);
    }

    [Fact]
    public void ReadStatus_ReadsStringStatus() {
        McpClient.McpTaskFollow.ReadStatus(Json("""{"taskId":"t","status":"completed"}""")).Should().Be("completed");
        McpClient.McpTaskFollow.ReadStatus(Json("""{"taskId":"t"}""")).Should().BeEmpty();
        McpClient.McpTaskFollow.ReadStatus(null).Should().BeEmpty();
    }

    [Fact]
    public async Task FollowAsync_PollsUntilCompleted_ThenReadsFinalResult() {
        var calls = new List<string>();
        var delays = 0;
        Task<JsonRpcResponse> Send(McpProtocol.McpMethod method, string taskId, CancellationToken ct) {
            calls.Add($"{method.ToValue()}:{taskId}");
            return Task.FromResult(calls.Count switch {
                1 => Ok("""{"taskId":"t-1","status":"working"}"""),
                2 => Ok("""{"taskId":"t-1","status":"completed"}"""),
                _ => Ok("""{"content":[{"type":"text","text":"done"}],"isError":false}"""),
            });
        }
        Task Delay(TimeSpan span, CancellationToken ct) { delays++; return Task.CompletedTask; }

        var result = await McpClient.McpTaskFollow.FollowAsync("t-1", 10, 60000, Send, Delay, CancellationToken.None);

        result.IsError.Should().BeFalse();
        result.Content.Should().ContainSingle().Which.Text.Should().Be("done");
        calls.Should().Equal("tasks/get:t-1", "tasks/get:t-1", "tasks/result:t-1");
        delays.Should().Be(1);
    }

    [Theory]
    [InlineData("failed", "未完成: failed")]
    [InlineData("cancelled", "未完成: cancelled")]
    public async Task FollowAsync_TerminalFailureStatuses_ReturnErrorResult(string terminal, string expected) {
        var statusJson = terminal == "failed"
            ? """{"taskId":"t-1","status":"failed"}"""
            : """{"taskId":"t-1","status":"cancelled"}""";
        Task<JsonRpcResponse> Send(McpProtocol.McpMethod method, string taskId, CancellationToken ct)
            => Task.FromResult(Ok(statusJson));
        Task Delay(TimeSpan span, CancellationToken ct) => Task.CompletedTask;

        var result = await McpClient.McpTaskFollow.FollowAsync("t-1", 10, 60000, Send, Delay, CancellationToken.None);

        result.IsError.Should().BeTrue();
        result.Content[0].Text.Should().Contain(expected);
    }

    [Fact]
    public async Task FollowAsync_JsonRpcError_ReturnsErrorResult() {
        Task<JsonRpcResponse> Send(McpProtocol.McpMethod method, string taskId, CancellationToken ct)
            => Task.FromResult(new JsonRpcResponse { Error = new JsonRpcError { Code = -32601, Message = "method not found" } });
        Task Delay(TimeSpan span, CancellationToken ct) => Task.CompletedTask;

        var result = await McpClient.McpTaskFollow.FollowAsync("t-1", 10, 60000, Send, Delay, CancellationToken.None);

        result.IsError.Should().BeTrue();
        result.Content[0].Text.Should().Contain("查询失败: method not found");
    }

    [Fact]
    public async Task FollowAsync_StillWorkingAfterDeadline_ReturnsTimeoutError() {
        Task<JsonRpcResponse> Send(McpProtocol.McpMethod method, string taskId, CancellationToken ct)
            => Task.FromResult(Ok("""{"taskId":"t-1","status":"working"}"""));
        Task Delay(TimeSpan span, CancellationToken ct) => Task.CompletedTask;

        var result = await McpClient.McpTaskFollow.FollowAsync("t-1", 1, 1, Send, Delay, CancellationToken.None);

        result.IsError.Should().BeTrue();
        result.Content[0].Text.Should().Contain("超时未完成");
    }

    [Fact]
    public void Flags_MasterAndSubSwitches_GateByEnvironment() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_MCP_TASKS");
        var prevCap = Environment.GetEnvironmentVariable("JCC_MCP_TASKS_CAPABILITY");
        var prevFollow = Environment.GetEnvironmentVariable("JCC_MCP_TASKS_FOLLOW");
        try {
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS", "0");
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_CAPABILITY", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_FOLLOW", "1");
            JccFeatureFlags.McpTasksEnabled.Should().BeFalse();
            JccFeatureFlags.McpTasksCapabilityEnabled.Should().BeFalse();
            JccFeatureFlags.McpTasksFollowEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_MCP_TASKS", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_CAPABILITY", "0");
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_FOLLOW", "0");
            JccFeatureFlags.McpTasksEnabled.Should().BeTrue();
            JccFeatureFlags.McpTasksCapabilityEnabled.Should().BeFalse();
            JccFeatureFlags.McpTasksFollowEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_CAPABILITY", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_FOLLOW", "1");
            JccFeatureFlags.McpTasksCapabilityEnabled.Should().BeTrue();
            JccFeatureFlags.McpTasksFollowEnabled.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS", prevMaster);
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_CAPABILITY", prevCap);
            Environment.SetEnvironmentVariable("JCC_MCP_TASKS_FOLLOW", prevFollow);
        }
    }
}
