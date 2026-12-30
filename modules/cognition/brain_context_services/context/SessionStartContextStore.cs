namespace Core.Context;

/// <summary>
/// 会话启动 Hook 注入的上下文缓存（TASK130-A6）。
/// <para>
/// 为什么需要这个 store：SessionStart hook 在 <c>chatinit-pipeline</c> 里只执行一次，
/// 而运行期通知必须 append-only 进历史（不改写系统前缀），故把文本暂存于此，
/// 由 <see cref="SessionStartContextMiddleware"/> 在预处理阶段经 <c>AppendRuntimeNoticeAsync</c> 追加。
/// </para>
/// </summary>
public interface ISessionStartContextStore {
    /// <summary>写入指定会话的启动上下文；传 null/空白表示清空（防止上一轮残留）。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="text">要注入的上下文文本。</param>
    void Set(SessionId sessionId, string? text);

    /// <summary>取指定会话的启动上下文；sessionId 不匹配返回 null（防串会话）。</summary>
    /// <param name="sessionId">会话标识。</param>
    string? Get(SessionId sessionId);
}

/// <inheritdoc />
/// <remarks>
/// 单写（会话初始化）多读（每回合预处理）场景，用不可变槽位 + <see cref="Volatile"/> 换引用，
/// 不引入锁原语（JCC4008 基线只减不增）。
/// </remarks>
public sealed partial class SessionStartContextStore : ServiceEntity, ISessionStartContextStore {
    private sealed record Slot(SessionId SessionId, string Text);

    private Slot? _slot;

    /// <inheritdoc />
    public void Set(SessionId sessionId, string? text) {
        if (sessionId.IsEmpty) throw new ArgumentException("会话标识不能为空", nameof(sessionId));
        var normalized = text?.Trim();
        Volatile.Write(
            ref _slot,
            string.IsNullOrEmpty(normalized) ? null : new Slot(sessionId, normalized));
    }

    /// <inheritdoc />
    public string? Get(SessionId sessionId) {
        var slot = Volatile.Read(ref _slot);
        return slot is not null && slot.SessionId == sessionId
            ? slot.Text
            : null;
    }
}
