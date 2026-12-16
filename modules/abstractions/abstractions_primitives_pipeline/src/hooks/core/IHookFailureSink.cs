namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// 一条钩子失败记录 — 只承载“模型需要知道”的失败事实，不参与钩子阻断裁决。
/// </summary>
/// <param name="HookName">钩子展示名/命令。</param>
/// <param name="HookEvent">触发事件。</param>
/// <param name="Outcome">失败类别（Blocking / NonBlockingError / Cancelled）。</param>
/// <param name="Detail">错误/输出摘要。</param>
/// <param name="EndedAt">结束时刻（事件去重键的一部分）。</param>
public sealed record HookFailureRecord(
    string HookName,
    HookEvent HookEvent,
    HookOutcome Outcome,
    string? Detail,
    DateTimeOffset EndedAt);

/// <summary>
/// 钩子失败汇聚点 — 与事件广播解耦，避免为了感知失败而全局打开高噪声事件流（ADR 0217）。
/// </summary>
public interface IHookFailureSink {
    /// <summary>登记一条钩子失败。</summary>
    /// <param name="record">失败记录。</param>
    void Report(HookFailureRecord record);

    /// <summary>尝试取出一条失败记录。</summary>
    /// <param name="record">取出的记录；未取到时为 null。</param>
    /// <returns>取到返回 true。</returns>
    bool TryDequeue([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out HookFailureRecord record);
}

/// <summary>
/// 线程安全的钩子失败汇聚实现 — 单写多读由 <see cref="System.Collections.Concurrent.ConcurrentQueue{T}"/> 保证。
/// </summary>
public sealed class HookFailureSink : IHookFailureSink {
    private readonly System.Collections.Concurrent.ConcurrentQueue<HookFailureRecord> _records = new();

    /// <inheritdoc />
    public void Report(HookFailureRecord record) {
        ArgumentNullException.ThrowIfNull(record);
        _records.Enqueue(record);
    }

    /// <inheritdoc />
    public bool TryDequeue([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out HookFailureRecord record) => _records.TryDequeue(out record);
}