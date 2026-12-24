namespace Core.Scheduling.Tasks;

/// <summary>
/// teammate 状态快照 — 供 GUI 渲染子会话树（含 ParentSessionId/Task/IsIdle 等，弥补 GetActiveTeammatesAsync 只返回 ID 的不足）。
/// </summary>
public sealed record TeammateStateSnapshot(
    TeammateId TeammateId,
    SessionId? ParentSessionId,
    string Task,
    bool IsIdle,
    int TurnCount,
    string? LastResult);
