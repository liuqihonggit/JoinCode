namespace NativeTui.Host;

/// <summary>
/// TUI 权限确认处理器（M7-3）— 引擎 PendingConfirmation 交互闭环的引擎侧实现：
/// 转发 TuiPermissionBridge（对话框交互）+ 按结果应用统一确认副作用
/// （TASK158: Allow 临时批准 1 分钟；AlwaysAllow 由 PermissionAwareToolExecutor 按作用域规则持久化；
/// 允许类动作保留 levelTag 同级批准 — 对齐 CLI/GUI 同一实现 <see cref="PermissionConfirmationEffects"/>）。
/// </summary>
public sealed class TuiPermissionConfirmationHandler(TuiPermissionBridge bridge, IToolPermissionManager? permissionManager = null)
    : IPermissionConfirmationHandler {
    /// <summary>交互桥（shell 对话框）。</summary>
    public TuiPermissionBridge Bridge { get; } = bridge;

    /// <summary>工具权限管理器（可选 — 无权限系统时仅交互不批准）。</summary>
    public IToolPermissionManager? PermissionManager { get; } = permissionManager;

    /// <summary>
    /// 挂起对话框等待用户确认并按结果应用副作用 — 用户选择经 bridge 返回，
    /// Allow 的临时批准使 PermissionAwareToolExecutor 允许后重跑权限管道对本工具直接 Granted；
    /// AlwaysAllow 的规则持久化由执行器统一落地，处理器不写宽工具级规则。
    /// </summary>
    public PermissionConfirmResult Confirm(string toolName, string confirmationPrompt, string? ruleContent = null) {
        var result = Bridge.Confirm(toolName, confirmationPrompt, ruleContent);
        ApplyConfirmationEffects(toolName, confirmationPrompt, result.Action);
        return result;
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

    /// <summary>按确认结果应用统一副作用（TASK158 — 与 CLI/GUI 同一实现；AlwaysAllow 不在处理器内批准）。</summary>
    private void ApplyConfirmationEffects(string toolName, string confirmationPrompt, PermissionConfirmAction action) {
        PermissionConfirmationEffects.Apply(PermissionManager, toolName, confirmationPrompt, action);
    }
}
