namespace Core.Utils;

/// <summary>
/// 主机上下文快照 — 主机定期同步给所有从机，用于故障转移。
/// <para>完整上下文：路由表 + 未投递消息 + 编译队列状态。</para>
/// </summary>
public sealed record HostContextSnapshot {
    /// <summary>快照时间戳。</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>主机进程标识。</summary>
    public required ProcessId HostProcessId { get; init; }

    /// <summary>路由表 — AgentId → ProcessId 映射。</summary>
    public required IReadOnlyDictionary<string, string> RoutingTable { get; init; }

    /// <summary>未投递消息 — AgentId → 待投递消息字节列表（序列化后）。</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<ReadOnlyMemory<byte>>> PendingMessages { get; init; }

    /// <summary>全局编译队列状态 — 排队中 + 执行中的编译任务。</summary>
    public required BuildQueueState BuildQueue { get; init; }
}
