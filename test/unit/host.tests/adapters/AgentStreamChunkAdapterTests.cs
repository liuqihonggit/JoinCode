namespace Host.Tests.Adapters;

public sealed class AgentStreamChunkAdapterTests {
    [Fact]
    public void ToChatStreamEvent_Error_MapsToSystemNotice() {
        var chunk = new AgentStreamChunk {
            Type = AgentStreamChunkType.Error,
            Content = "boom",
            AgentId = AgentId.From("agent-1")
        };

        var evt = AgentStreamChunkAdapter.ToChatStreamEvent(chunk);

        Assert.NotNull(evt);
        Assert.Equal(ChatStreamEventType.SystemNotice, evt.Type);
        Assert.Equal("boom", evt.Content);
    }

    [Fact]
    public void ToChatStreamEvent_ToolCallEnd_PreservesToolErrorCode() {
        var chunk = new AgentStreamChunk {
            Type = AgentStreamChunkType.ToolCallEnd,
            ToolName = "Bash",
            ToolCallId = ToolCallId.From("call-1"),
            ToolResultText = "permission denied",
            IsToolError = true,
            ToolErrorCode = "PD002",
            AgentId = AgentId.From("agent-1")
        };

        var evt = AgentStreamChunkAdapter.ToChatStreamEvent(chunk);

        Assert.NotNull(evt);
        Assert.Equal("PD002", evt.ToolErrorCode);
    }

    [Fact]
    public void ToChatStreamEvent_ThinkingEnd_ReturnsNull() {
        var chunk = new AgentStreamChunk {
            Type = AgentStreamChunkType.ThinkingEnd,
            AgentId = AgentId.From("agent-1")
        };

        Assert.Null(AgentStreamChunkAdapter.ToChatStreamEvent(chunk));
    }
}
