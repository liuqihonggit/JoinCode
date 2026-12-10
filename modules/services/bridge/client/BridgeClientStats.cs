namespace Core.Bridge;

/// <summary>
/// Bridge 客户端消息统计 — 5 个字段的聚合,用 <see cref="Interlocked"/> 保持线程安全
/// </summary>
/// <remarks>
/// 4 个 long 计数器在传输层事件回调线程递增,用 <see cref="Interlocked"/> 原子操作;
/// <see cref="StartedAt"/> 仅在 Actor Consumer 线程读写,无需原子。
/// </remarks>
internal struct BridgeClientStats {
    /// <summary>累计接收消息数</summary>
    public long Received;
    /// <summary>累计处理消息数</summary>
    public long Processed;
    /// <summary>累计过滤 Echo 消息数</summary>
    public long EchoFiltered;
    /// <summary>累计过滤重复消息数</summary>
    public long DuplicatesFiltered;
    /// <summary>启动时间(Actor Consumer 线程独占)</summary>
    public DateTime StartedAt;

    /// <summary>记录接收到一条消息(线程安全)</summary>
    public void RecordReceived() => Interlocked.Increment(ref Received);
    /// <summary>记录处理完成一条消息(线程安全)</summary>
    public void RecordProcessed() => Interlocked.Increment(ref Processed);
    /// <summary>记录过滤一条 Echo 消息(线程安全)</summary>
    public void RecordEchoFiltered() => Interlocked.Increment(ref EchoFiltered);
    /// <summary>记录过滤一条重复消息(线程安全)</summary>
    public void RecordDuplicatesFiltered() => Interlocked.Increment(ref DuplicatesFiltered);
    /// <summary>设置启动时间(Actor Consumer 线程独占,无需原子)</summary>
    public void MarkStarted(DateTime now) => StartedAt = now;
}
