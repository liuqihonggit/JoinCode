namespace JoinCode.Clock.DependencyInjection;

/// <summary>
/// Clock 工程服务注册静态类 — 提供 AddClockServices/AddGoalServices 扩展方法
/// </summary>
public static partial class ServiceRegistration {
    /// <summary>
    /// 注册 Clock 工程全部服务 — 等价于调用 AddGoalServices
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <returns>原服务集合，供链式调用</returns>
    public static IServiceCollection AddClockServices(this IServiceCollection services) {
        services.AddGoalServices();
        return services;
    }

    /// <summary>
    /// 注册 Goal 引擎相关服务 — 评估器、心跳、模板注册表、引擎等
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <returns>原服务集合，供链式调用</returns>
    public static IServiceCollection AddGoalServices(this IServiceCollection services) {
        // IGoalEvaluator / IGoalHeartbeat / IGoalGraphTemplateRegistry / IGoalEngine / IGoalEnginePostConfigure
        // 由 services/engine.yaml 的 goal 场景声明（ADR 0180 §6），ClockModule 调
        // AddJoinCodeEngineScenarioServices("goal") 取用；这里只保留 IAgentRunner 别名工厂。
        services.AddSingleton<IAgentRunner>(static sp => (IAgentRunner)sp.GetRequiredService<IGoalEngine>());
        return services;
    }
}