namespace JoinCode.Abstractions.Hooks;

/// <summary>中断 Hook 管理器接口 — 回合被打断时执行 Interrupt Hook（只通知，不可阻断）</summary>
public interface IInterruptHookManager {
    /// <summary>执行 Interrupt Hook — 载荷含会话 ID，以及（子开关开时）中断来源与原因</summary>
    /// <param name="context">中断上下文。</param>
    /// <param name="ct">取消令牌。</param>
    Task OnInterruptAsync(InterruptHookContext context, CancellationToken ct = default);
}

/// <summary>Interrupt Hook 上下文 — 会话 ID、中断来源（user / session / system）与原因</summary>
public sealed partial class InterruptHookContext {
    /// <summary>会话 ID</summary>
    public required SessionId SessionId { get; init; }
    /// <summary>中断来源 — user（用户）/ session（另一会话）/ system（系统）</summary>
    public required string Source { get; init; }
    /// <summary>中断原因（可选）</summary>
    public string? Reason { get; init; }
}
