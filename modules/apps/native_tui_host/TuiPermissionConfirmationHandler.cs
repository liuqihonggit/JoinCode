namespace NativeTui.Host;

/// <summary>
/// TUI 权限确认处理器（M7-3）— 引擎 PendingConfirmation 交互闭环的引擎侧实现：
/// 只负责把引擎确认点转发给 TuiPermissionBridge 并返回用户选择。
/// 批准副作用由 <c>PermissionAwareToolExecutor</c> 独占：Allow 只给确认后的重跑发单次票据，
/// AlwaysAllow 按 command / ruleContent 生成作用域规则并持久化（TASK161）。
/// </summary>
public sealed class TuiPermissionConfirmationHandler(TuiPermissionBridge bridge)
    : IPermissionConfirmationHandler {
    /// <summary>交互桥（shell 对话框）。</summary>
    public TuiPermissionBridge Bridge { get; } = bridge;

    /// <summary>
    /// 挂起对话框等待用户确认 — 用户选择经 bridge 返回，处理器不再本地批准任何工具或危险等级。
    /// </summary>
    public PermissionConfirmResult Confirm(string toolName, string confirmationPrompt, string? ruleContent = null) {
        return Bridge.Confirm(toolName, confirmationPrompt, ruleContent);
    }

    /// <summary>
    /// 异步确认入口（ADR 0142 接口形态）— 取消视为拒绝（fail-closed，对齐 CLI 先例）；
    /// 同步转发 bridge 挂起对话框（TCS 异步续延，引擎回合线程等按键解除）。
    /// </summary>
    public Task<PermissionConfirmResult> ConfirmAsync(string toolName, string confirmationPrompt, string? ruleContent = null, CancellationToken cancellationToken = default) {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(PermissionConfirmResult.Of(PermissionConfirmAction.Deny));
        return Task.FromResult(Confirm(toolName, confirmationPrompt, ruleContent));
    }
}
