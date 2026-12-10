namespace Core.Agents.Coordinator;

/// <summary>广播消息 — 对应 BroadcastMessageAsync</summary>
public sealed record BroadcastMsgCmd(
    string TeamId,
    string SenderId,
    string Content,
    string? MessageType,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
