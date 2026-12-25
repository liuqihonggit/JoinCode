namespace Core.Agents;

/// <summary>
/// 蜂群编队下发守卫中间件 — 位于统一 spawn 管线（<c>swarm-formation-guard-mw</c>，priority 150：定义解析后、提示词装配前）。
/// 识别 <see cref="JoinCode.Abstractions.Models.Goal.SwarmRuntimeContext"/> 后校验执行者必须是叶子：
/// 角色为 <see cref="AgentRole.Executor"/>、变体合法、白名单不得包含派发/蜂群控制工具、只读变体不得使用 worktree；
/// 违规即抛异常 fail-closed（DSG080）。
/// </summary>
public sealed class SwarmFormationGuardMiddleware : ServiceEntity, IUnifiedSpawnMiddleware {
    private static readonly FrozenSet<string> AllowedVariants = FrozenSet.Create(
        StringComparer.Ordinal, "code", "search", "explore", "verification");

    private static readonly FrozenSet<string> ForbiddenBeeTools = FrozenSet.Create(
        StringComparer.Ordinal,
        "agent", "fork", "subagent_control", "plan_agent", "explore_agent",
        "verification_agent", "general_agent", "guide_agent",
        "swarm_spawn", "swarm_batch", "swarm_delete", "swarm_list",
        "swarm_status", "swarm_control", "swarm_wait");

    /// <summary>中间件错误处理策略：向上传播（失败即中断 spawn）。</summary>
    public ErrorBehavior OnError => ErrorBehavior.Propagate;

    /// <inheritdoc/>
    public Task InvokeAsync(UnifiedSpawnContext context, MiddlewareDelegate<UnifiedSpawnContext> next, CancellationToken ct) {
        if (context.IsMainAgent || context.SpawnOptions is not { } options)
            return next(context, ct);
        var swarm = options.SwarmContext;
        if (swarm is null)
            return next(context, ct);
        // 已下发蜜蜂的编队审计不受总开关关闭影响；角色隔离子开关控制是否回退旧行为（ctl 硬扣除恒定）。
        if (JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.SwarmFormationRoleIsolationOwnEnabled)
            AuditLeaf(swarm, options);
        return next(context, ct);
    }

    private static void AuditLeaf(
        JoinCode.Abstractions.Models.Goal.SwarmRuntimeContext swarm,
        JoinCode.Abstractions.Interfaces.AgentSpawnOptions options) {
        var prefix = $"[SWARM_AUDIT] swarm={swarm.SwarmId.Value} node={swarm.NodeId}";
        if (options.Role != AgentRole.Executor)
            throw new InvalidOperationException($"{prefix} 蜜蜂角色必须是 Executor，实际为 {options.Role}（fail-closed）");
        if (string.IsNullOrWhiteSpace(swarm.Variant) || !AllowedVariants.Contains(swarm.Variant))
            throw new InvalidOperationException($"{prefix} 蜜蜂变体非法: '{swarm.Variant}'（允许: {string.Join(",", AllowedVariants)}）");
        if (swarm.Boundaries is null)
            throw new InvalidOperationException($"{prefix} 蜜蜂缺少 SwarmBoundaries（fail-closed）");

        var allowedTools = options.AllowedTools?.ToList() ?? [];
        var offending = allowedTools.FirstOrDefault(tool =>
            ForbiddenBeeTools.Contains(tool) || tool.StartsWith("swarm_", StringComparison.Ordinal));
        if (offending is not null)
            throw new InvalidOperationException($"{prefix} 蜜蜂白名单不得包含派发/蜂群控制工具: {offending}（fail-closed）");

        if (!string.Equals(swarm.Variant, "code", StringComparison.Ordinal)
            && options.IsolationMode == AgentIsolationMode.Worktree)
            throw new InvalidOperationException($"{prefix} 只读变体 {swarm.Variant} 不得使用 worktree 隔离（fail-closed）");
    }
}