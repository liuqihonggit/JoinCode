namespace JoinCode.Gui.Hosting;

/// <summary>
/// GUI 权限确认处理器 — 把引擎的同步确认点（<see cref="IPermissionConfirmationHandler"/>）
/// 转接为宿主注入的异步委托（WebUI 模式 = PermissionPromptBroker 浏览器回帖；Avalonia 模式 = PermissionDialog）。
/// 未注入委托 / 取消 / 非法决策一律拒绝（fail-closed）。
/// 只返回用户选择；批准副作用由 <c>PermissionAwareToolExecutor</c> 独占（TASK161）。
/// </summary>
[Register(typeof(IPermissionConfirmationHandler), JoinCode.Abstractions.Attributes.ServiceLifetime.Singleton)]
public sealed class GuiPermissionConfirmationHandler : IPermissionConfirmationHandler {
    /// <summary>宿主注入的确认委托 — 由 <see cref="IJccChatSession.PermissionConfirmationHandler"/> 转发赋值</summary>
    public Func<PermissionConfirmationRequest, Task<PermissionConfirmationDecision>>? Handler { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// GUI 弹窗（浏览器 PermissionPrompt / Avalonia PermissionDialog）当前只采集动作，不采集补充说明 —
    /// 因此 <see cref="PermissionConfirmResult.Feedback"/> 恒为 null（与 CLI <c>^</c> 提示符同状态）。
    /// 采集通道要动 web 协议的 <c>permission/response</c> 载荷与两个前端的输入框，属独立任务。
    /// </remarks>
    public async Task<PermissionConfirmResult> ConfirmAsync(string toolName, string confirmationPrompt, string? ruleContent = null, CancellationToken cancellationToken = default) {
        var handler = Handler;
        if (handler is null || cancellationToken.IsCancellationRequested)
            return PermissionConfirmResult.Of(PermissionConfirmAction.Deny);

        PermissionConfirmationDecision decision;
        try {
            decision = await handler(
                new PermissionConfirmationRequest(toolName, confirmationPrompt, RequestId: null, RuleContent: ruleContent) {
                    DangerLevel = DangerLevelPromptParser.ParseLevelFromPrompt(confirmationPrompt)
                }).WaitAsync(cancellationToken);
        } catch (OperationCanceledException) {
            return PermissionConfirmResult.Of(PermissionConfirmAction.Deny);
        }

        if (decision == PermissionConfirmationDecision.Deny)
            return PermissionConfirmResult.Of(PermissionConfirmAction.Deny);

        return PermissionConfirmResult.Of(decision == PermissionConfirmationDecision.AlwaysAllow
            ? PermissionConfirmAction.AlwaysAllow
            : PermissionConfirmAction.Allow);
    }
}
