namespace Core.Permission;

/// <summary>
/// 工具列表权限中间件 — 检查自动批准/拒绝工具列表（TASK070 P2 / TASK158 — 规则内容唯一匹配入口）：
/// 工具级规则（无 RuleContent）→ 整工具决策（既有语义）；
/// 内容规则（"Bash(npm run:*)" / "WebFetch(domain:example.com)" / 命令精确）→
/// 委托 <see cref="PermissionRuleParser.MatchesArguments"/> 按本次参数匹配；
/// 未命中或无法判定继续判定链（落确认/域名中间件），禁止退化为整工具放行。
/// Default/Auto/Plan 模式下均生效。
/// </summary>
[Register(typeof(IPermissionMiddleware), ServiceLifetime.Singleton)]
public sealed partial class ToolListPermissionMiddleware : ServiceEntity, IPermissionMiddleware {
    /// <inheritdoc />

    /// <inheritdoc />

    /// <inheritdoc />
    public Task InvokeAsync(PermissionCheckContext context, MiddlewareDelegate<PermissionCheckContext> next, CancellationToken ct) {
        // 文件类工具带路径参数时不在此短路 — 工具级 allow 名单不得绕过路径级边界
        // (工作目录内外、敏感路径、deny 规则由 PathPermissionMiddleware 决策链判定；ADR 0138)
        if (context.Arguments is not null &&
            PermissionCheckContext.ExtractPathFromArguments(context.Arguments) is not null &&
            (PermissionCheckContext.IsFileReadTool(context.ToolName) || PermissionCheckContext.IsFileWriteTool(context.ToolName))) {
            return next(context, ct);
        }

        // 自动拒绝列表（deny 优先于 allow — 前缀规则 deny 同样参数匹配才拒绝）
        if (MatchesRule(context, context.AutoRejectedTools, context.Config.AutoRejectedTools)) {
            context.Result = ToolPermissionCheckResult.Rejected("工具在自动拒绝列表中");
            return Task.CompletedTask;
        }

        // 自动批准列表
        if (MatchesRule(context, context.AutoApprovedTools, context.Config.AutoApprovedTools)) {
            context.Result = ToolPermissionCheckResult.Approved();
            return Task.CompletedTask;
        }

        return next(context, ct);
    }

    /// <summary>
    /// 规则集匹配（TASK158 — 工具级 + 内容级统一语义；TASK162 — 同工具多规则全部参与）：
    /// 集合含工具名且该工具任意一条规则命中本次参数 → true。
    /// 规则内容无法判定/全部未命中返回 false 继续判定链（落确认，不整工具放行）。
    /// </summary>
    private static bool MatchesRule(
        PermissionCheckContext context,
        HashSet<string> toolNames,
        Structura.Collections.ImmutableHamT<string, ToolPermissionRuleGroup> rules) {
        if (!toolNames.Contains(context.ToolName)) {
            return false;
        }

        var matchedRules = rules.RulesFor(context.ToolName);
        // 规则缺失视作不可判定（fail-closed）— 集合与配置字典不一致时禁止退化为整工具放行。
        return matchedRules.Any(rule => PermissionRuleParser.MatchesArguments(rule.RuleContent, context.Arguments));
    }
}
