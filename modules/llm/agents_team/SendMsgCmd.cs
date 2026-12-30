namespace Core.Agents.Coordinator;

/// <summary>发送团队消息 — 对应 SendMessageAsync</summary>
public sealed record SendMsgCmd(
    TeamId TeamId,
    AgentId SenderId,
    string Content,
    string? MessageType,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
