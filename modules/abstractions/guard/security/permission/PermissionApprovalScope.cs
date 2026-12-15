namespace JoinCode.Abstractions.Security.Permission;

/// <summary>本次工具调用的审批来源 — 区分人类 Ask 与无人值守下的 AI 主管审核。</summary>
public enum PermissionGrantSource {
    /// <summary>未审批。</summary>
    None,
    /// <summary>人类在权限管道 Ask 中批准。</summary>
    Human,
    /// <summary>Bypass/Unattended 下的 AI 主管审核批准（无用户）。</summary>
    AiSupervisor,
}

/// <summary>
/// 权限审批作用域 — 标记「本次工具调用的重试已获授权」。
/// <para>
/// 人类审批由 <c>PermissionAwareToolExecutor</c> 在用户批准后重跑管道时进入；
/// 无人值守审批由权限中间件在 AI 主管审核通过后进入。
/// AI 工具参数无法伪造 AsyncLocal，因此该信号可作为「审批票据」的最小实现（一次性、绑定同一次工具调用）。
/// </para>
/// </summary>
public static class PermissionApprovalScope {
    private static readonly AsyncLocal<PermissionGrantSource> s_source = new();

    /// <summary>当前执行上下文是否已有审批（人类或 AI 主管）。</summary>
    public static bool IsApprovedOnce => s_source.Value != PermissionGrantSource.None;

    /// <summary>当前审批来源。</summary>
    public static PermissionGrantSource Source => s_source.Value;

    /// <summary>进入「人类审批」作用域；释放后恢复原值。</summary>
    /// <returns>作用域句柄。</returns>
    public static IDisposable EnterApprovedOnce() {
        var previous = s_source.Value;
        s_source.Value = PermissionGrantSource.Human;
        return new RestoreScope(previous);
    }

    /// <summary>进入「AI 主管审批」作用域；释放后恢复原值。</summary>
    /// <returns>作用域句柄。</returns>
    public static IDisposable EnterAiSupervisor() {
        var previous = s_source.Value;
        s_source.Value = PermissionGrantSource.AiSupervisor;
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(PermissionGrantSource previous) : IDisposable {
        /// <inheritdoc />
        public void Dispose() => s_source.Value = previous;
    }
}