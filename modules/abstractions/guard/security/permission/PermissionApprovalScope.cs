namespace JoinCode.Abstractions.Security.Permission;

/// <summary>
/// 权限审批作用域 — 标记「本次工具调用的重试已由人类在权限管道确认」。
/// <para>
/// 只有 <c>PermissionAwareToolExecutor</c> 在用户批准后重跑管道时进入该作用域；
/// shell 删除链据此跳过 AI 自证的二阶段 hash 确认。AI 工具参数无法伪造 AsyncLocal，
/// 因此该信号可作为「人类确认票据」的最小实现（一次性、绑定同一次工具调用）。
/// </para>
/// </summary>
public static class PermissionApprovalScope {
    private static readonly AsyncLocal<bool> s_approved = new();

    /// <summary>当前执行上下文是否已有人类审批。</summary>
    public static bool IsApprovedOnce => s_approved.Value;

    /// <summary>进入「已审批」作用域；释放后恢复原值。</summary>
    /// <returns>作用域句柄。</returns>
    public static IDisposable EnterApprovedOnce() {
        var previous = s_approved.Value;
        s_approved.Value = true;
        return new RestoreScope(previous);
    }

    /// <summary>恢复作用域原值的句柄。</summary>
    private sealed class RestoreScope(bool previous) : IDisposable {
        /// <inheritdoc />
        public void Dispose() => s_approved.Value = previous;
    }
}