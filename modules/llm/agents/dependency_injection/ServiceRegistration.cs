namespace JoinCode.Agents.DependencyInjection;


/// <summary>
/// Agents 子系统的 DI 注册
/// </summary>
public static partial class ServiceRegistration {
    /// <summary>
    /// 注册 Agents 子系统核心服务 — 反思记忆等基础依赖
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <returns>服务集合（链式调用）</returns>
    public static IServiceCollection AddAgentServices(this IServiceCollection services) {
        services.AddSingleton<Lazy<IWorktreePipelineOperations>>(sp => new Lazy<IWorktreePipelineOperations>(sp.GetRequiredService<IWorktreePipelineOperations>));
        return services;
    }

    /// <summary>
    /// 注册 Release 模式下的 Agent 服务 — 包含协调器全部依赖
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <returns>服务集合（链式调用）</returns>
    public static IServiceCollection AddReleaseModeAgentServices(this IServiceCollection services) {
        services.AddAgentCoordinatorServices();

        return services;
    }

    /// <summary>
    /// 注册 Agent 协调器服务 — Spawn/Fork 管道、权限、团队等依赖（大部分由 清单声明 源码生成器自动注册）
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <returns>服务集合（链式调用）</returns>
    public static IServiceCollection AddAgentCoordinatorServices(this IServiceCollection services) {
        // IAgentWorktreeManager — 由清单声明驱动注册
        // AgentCoreDependencies — 由清单声明驱动注册
        // AgentPermissionDependencies — 由清单声明驱动注册
        // AgentTeamDependencies — 由清单声明驱动注册
        // AgentCoordinator — 两个接口均自动注册

        // IPaneBackend — 由清单声明驱动注册（PaneBackendSelector，运行时选择 Tmux/iTerm2/InProcess）

        // Spawn 中间件 — 清单声明 源码生成器自动注册
        // AgentSpawn 管道 — 由 [RegisterMiddleware] + 生成器自动注册

        // IAgentService — 由清单声明驱动注册（AgentServiceImpl）
        // AgentServiceDependencies — 由清单声明驱动注册（init 属性 record，DI 通过构造函数解析）

        // Fork 中间件 — 清单声明 源码生成器自动注册
        // Fork 管道 — 由 [RegisterMiddleware] + 生成器自动注册
        // IForkSubAgentManager — 由清单声明驱动注册（ForkSubAgentManager）
        // ForkManagerDependencies — 由清单声明驱动注册（主构造函数参数均为 DI 接口）

        return services;
    }
}