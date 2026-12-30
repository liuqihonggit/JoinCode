namespace JoinCode.Abstractions.Interfaces;

/// <summary>蜂群单节点状态摘要（L0 契约 DTO，供引擎事件泵向 TUI/Bridge 消费方推送蜂群树快照）。</summary>
public sealed record SwarmNodeSummary(
    BeeNodeId NodeId,
    string Role,
    string Goal,
    string State,
    int Depth = 0,
    IReadOnlyList<string>? DependsOn = null,
    int ToolUses = 0,
    int Tokens = 0,
    string? LastActivity = null,
    bool IsError = false);
