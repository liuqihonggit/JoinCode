namespace Core.Agents.Coordinator;

/// <summary>发送私信 — 对应 SendMessageToAgentAsync</summary>
public sealed record SendDirectMsgCmd(
    AgentId TargetAgentId,
    AgentId SenderId,
    string Content,
    string? MessageType,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
