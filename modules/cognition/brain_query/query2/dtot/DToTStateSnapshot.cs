namespace Core.Query.DToT;

/// <summary>D-ToT 状态快照 — 原子落盘，支撑 S3 跨轮恢复与审计。</summary>
internal sealed record DToTStateSnapshot(
    SessionId SessionId,
    DToTStateId StateId,
    NodeId CurrentNodeId,
    Dictionary<string, FactValue> Facts,
    List<EvidenceRecord> Evidence,
    List<DirectionChange> DirectionChanges,
    int S3Turns,
    DateTimeOffset UpdatedAt);
