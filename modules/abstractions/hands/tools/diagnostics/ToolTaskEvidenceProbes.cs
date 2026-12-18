namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 锁等待证据快照 — 进程级只读统计，不参与锁决策。
/// </summary>
/// <param name="ActiveWaiters">当前正在等待租约的调用数。</param>
/// <param name="TotalWaits">累计进入等待（首次占位失败）次数。</param>
/// <param name="TimeoutCount">累计等待超时次数。</param>
/// <param name="MaxWait">观测到的最长等待时长。</param>
/// <param name="LastWaitAt">最近一次等待开始时间（UTC）；从未等待为 null。</param>
public sealed record LockWaitEvidence(
    int ActiveWaiters, long TotalWaits, long TimeoutCount, TimeSpan MaxWait, DateTimeOffset? LastWaitAt);

/// <summary>
/// 锁等待探针 — 看门狗读取进程内锁等待证据；未装配实现时输出 <c>lock=unknown</c>，不伪造数据（ADR 0225）。
/// </summary>
public interface ILockWaitProbe {
    /// <summary>读取当前进程锁等待证据；不可读取时返回 null。</summary>
    LockWaitEvidence? TryGetSnapshot();
}

/// <summary>
/// 网络重连证据快照 — 进程级只读统计。
/// </summary>
/// <param name="Attempts">累计重连尝试次数。</param>
/// <param name="Successes">重连成功次数。</param>
/// <param name="Failures">单次重连尝试失败次数。</param>
/// <param name="GiveUps">达到最大次数后放弃的次数。</param>
/// <param name="ActiveReconnects">当前正在进行的重连循环数。</param>
/// <param name="LastAttemptAt">最近一次重连尝试时间（UTC）；从未尝试为 null。</param>
public sealed record NetworkReconnectEvidence(
    long Attempts, long Successes, long Failures, long GiveUps, int ActiveReconnects, DateTimeOffset? LastAttemptAt);

/// <summary>
/// 网络重连探针 — 看门狗读取 MCP 远程客户端重连证据；未装配实现时输出 <c>network=unknown</c>。
/// </summary>
public interface INetworkReconnectProbe {
    /// <summary>读取当前进程网络重连证据；不可读取时返回 null。</summary>
    NetworkReconnectEvidence? TryGetSnapshot();
}