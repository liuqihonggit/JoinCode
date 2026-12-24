namespace Core.Tests.Query.Perception;

/// <summary>恢复建议 — 写入默认升级，只读可重试，副作用未知先取消/换工具。</summary>
public sealed class ToolTaskRecoveryAdvisorTests {
    [Fact]
    public void Recommend_Suspect_ReturnsInspect() {
        var action = ToolTaskRecoveryAdvisor.Recommend(Snapshot("write", "file"), ToolTaskHealthState.Suspect);

        action.Should().Be(ToolTaskRecoveryAction.Inspect);
    }

    [Fact]
    public void Recommend_WriteTool_Escalates() {
        var action = ToolTaskRecoveryAdvisor.Recommend(Snapshot("write", "file"), ToolTaskHealthState.Escalated);

        action.Should().Be(ToolTaskRecoveryAction.Escalate);
    }

    [Fact]
    public void Recommend_ReadTool_Retries() {
        var action = ToolTaskRecoveryAdvisor.Recommend(Snapshot("read", "file"), ToolTaskHealthState.Escalated);

        action.Should().Be(ToolTaskRecoveryAction.Retry);
    }

    [Fact]
    public void Recommend_ShellTask_Cancels() {
        var action = ToolTaskRecoveryAdvisor.Recommend(Snapshot("bash", "shell"), ToolTaskHealthState.Escalated);

        action.Should().Be(ToolTaskRecoveryAction.Cancel);
    }

    [Fact]
    public void Recommend_McpTask_SwitchesTool() {
        var action = ToolTaskRecoveryAdvisor.Recommend(Snapshot("remote_search", "mcp"), ToolTaskHealthState.Escalated);

        action.Should().Be(ToolTaskRecoveryAction.SwitchTool);
    }

    [Fact]
    public void Classify_ReadTool_IsReadOnly() {
        ToolTaskRecoveryAdvisor.Classify(Snapshot("read_file", "file"))
            .Should().Be(ToolTaskIdempotencyClass.ReadOnly);
    }

    [Fact]
    public void Classify_WriteTool_IsNonRetryable() {
        ToolTaskRecoveryAdvisor.Classify(Snapshot("write_file", "file"))
            .Should().Be(ToolTaskIdempotencyClass.NonRetryable);
    }

    [Fact]
    public void Classify_ShellAndMcp_AreRetryableButNotAutoRestarted() {
        ToolTaskRecoveryAdvisor.Classify(Snapshot("bash", "shell"))
            .Should().Be(ToolTaskIdempotencyClass.Retryable);
        ToolTaskRecoveryAdvisor.Classify(Snapshot("remote_search", "mcp"))
            .Should().Be(ToolTaskIdempotencyClass.Retryable);
    }

    private static ToolTaskSnapshot Snapshot(string tool, string group) =>
        new(TaskId.From("tooltask-slow"), tool, group, SessionId.From("session"),
            DateTimeOffset.UtcNow - TimeSpan.FromMinutes(10), ToolTaskStatus.Running,
            TimeSpan.FromMinutes(10), null, null);
}