namespace Core.Agents.Coordinator.Liveness;

/// <summary>
/// 子代理卡死防护 DI 注册扩展 — 在 Agents 项目内部注册,可访问 internal 事件（ADR 0106）
/// </summary>
public static class SubAgentStallDefenseExtensions {
    /// <summary>
    /// 注册子代理卡死防护纵深防御体系所有组件
    /// </summary>
    /// <param name="services">DI 容器</param>
    /// <returns>已注册服务的 IServiceCollection 实例</returns>
    public static IServiceCollection AddSubAgentStallDefense(this IServiceCollection services) {
        // SubAgentLivenessScanner / SubAgentActivator / ProgressiveCompactor
        // 由 services/llm.yaml 以工厂零件声明（ADR 0182），这里只保留带启动副作用的协调器。

        // SubAgentStallDefenseCoordinator — 纵深防御协调器（集成层）
        services.AddSingleton<SubAgentStallDefenseCoordinator>(sp => {
            var scanner = sp.GetRequiredService<SubAgentLivenessScanner>();
            var activator = sp.GetRequiredService<SubAgentActivator>();
            var compactor = sp.GetRequiredService<ProgressiveCompactor>();
            var options = sp.GetRequiredService<SubAgentLivenessOptions>();
            var toolLifecycleKiller = sp.GetService<IToolLifecycleKiller>();
            var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<SubAgentStallDefenseCoordinator>();
            var coordinator = new SubAgentStallDefenseCoordinator(scanner, activator, compactor, options, toolLifecycleKiller, logger);
            coordinator.Start();
            return coordinator;
        });

        return services;
    }
}