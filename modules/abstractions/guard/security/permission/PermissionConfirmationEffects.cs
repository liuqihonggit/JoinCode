namespace JoinCode.Abstractions.Security.Permission;

/// <summary>
/// 权限确认结果副作用（TASK158 — TUI / CLI / GUI 三个宿主唯一实现）：
/// <list type="bullet">
/// <item><description><see cref="PermissionConfirmAction.Allow"/> — 临时批准工具 1 分钟，关闭“允许本次”后的同回合重试；</description></item>
/// <item><description><see cref="PermissionConfirmAction.AlwaysAllow"/> — 处理器不落地任何工具级批准，
/// 由 <c>PermissionAwareToolExecutor</c> 按 command / ruleContent 生成作用域规则并持久化，
/// 避免处理器写宽工具级规则导致同工具其他命令被一并放行；</description></item>
/// <item><description><see cref="PermissionConfirmAction.Deny"/> — 无批准副作用。</description></item>
/// </list>
/// 允许类动作（Allow / AlwaysAllow）保留会话级危险等级批准 — 同等级本会话免二次确认（非持久化）。
/// </summary>
public static class PermissionConfirmationEffects {
    /// <summary>“允许本次”临时批准时长 — 覆盖引擎确认后的同工具重试，不跨回合长期放行。</summary>
    public static readonly TimeSpan AllowDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 应用确认结果副作用 — 所有宿主共用，禁止各自复制批准逻辑。
    /// </summary>
    /// <param name="manager">工具权限管理器；null 表示当前无权限系统，静默跳过。</param>
    /// <param name="toolName">确认的工具名。</param>
    /// <param name="confirmationPrompt">确认提示（含可选 levelTag，用于解析危险等级）。</param>
    /// <param name="action">用户选择。</param>
    public static void Apply(
        IToolPermissionManager? manager,
        string toolName,
        string confirmationPrompt,
        PermissionConfirmAction action) {
        if (manager is null)
            return;

        if (action is not (PermissionConfirmAction.Allow or PermissionConfirmAction.AlwaysAllow))
            return;

        if (action == PermissionConfirmAction.Allow)
            manager.ApproveToolTemporarily(toolName, AllowDuration);

        var level = DangerLevelPromptParser.ParseLevelFromPrompt(confirmationPrompt);
        if (level is not null)
            manager.ApproveLevelTemporarily(level.Value);
    }
}
