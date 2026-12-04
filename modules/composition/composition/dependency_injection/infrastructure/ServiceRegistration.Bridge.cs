namespace Core.DependencyInjection;

public static partial class ServiceRegistration {
    /// <summary>
    /// 注册 Bridge 的管道组装：V1/V2 初始化管道、HandleWork 管道、Shutdown 管道、Run 管道。
    /// <para>
    /// BridgeConfig / SubAgentConcurrencyOptions / SubAgentLivenessOptions / BridgeApiClient /
    /// TransportConfiguration 已由 services/*.yaml 的工厂零件声明（ADR 0182）。
    /// </para>
    /// <para>
    /// 五条管道由 services/bridge.yaml 声明（场景 <c>bridge-pipelines</c>，工厂零件
    /// <see cref="BridgePipelineParts"/>）：装配入口只取场景子集，不再逐条写 lambda。
    /// </para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddBridgeServices(this IServiceCollection services) {
        RegisterSubAgentStallDefense(services);
        services.AddJoinCodeCompositionScenarioServices("bridge-pipelines");
        return services;
    }

    /// <summary>
    /// 注册子代理卡死防护纵深防御体系 L1-L4（ADR 0106）及其 HostedService。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    internal static void RegisterSubAgentStallDefense(IServiceCollection services) {
        // 注册活跃运行时时钟（ADR 0177）— SessionToolMap 监控 tick 推进它，ToolTaskHost 复用同一实例展示活跃/挂起
        services.AddSingleton<IActiveRuntimeClock>(_ => new ActiveRuntimeClock());
        // SessionToolMap / IToolLifecycleKiller 别名 / IToolTimeoutNotifier 均由 services/*.yaml 声明。
        // 唤醒器与唤醒目标注册表（ADR 0171）由 services/di.yaml 声明（同一实例三个身份）。
        services.AddSubAgentStallDefense();
        // 两个维护后台服务由 services/di.yaml 注册（id 短名 = 实现短名 → AddHostedService）
    }
}
