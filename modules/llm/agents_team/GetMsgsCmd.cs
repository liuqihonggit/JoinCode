namespace Core.Agents.Coordinator;

/// <summary>获取团队消息列表 — 对应 GetTeamMessagesAsync</summary>
public sealed record GetMsgsCmd(
    string TeamId,
    int Limit,
    TaskCompletionSource<IReadOnlyList<TeamMessage>> Reply) : TeamCommand;
