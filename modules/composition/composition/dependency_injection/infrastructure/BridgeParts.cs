namespace Core.DependencyInjection;

/// <summary>
/// Bridge 装配的工厂零件（ADR 0182）——装配由 services/di.yaml、services/bridge.yaml 声明，这里只负责「怎么造」。
/// <para>
/// 这些零件共享同一个特征：入参来自 <see cref="WorkflowConfig"/> 的派生字段，或需要显式选择构造函数，
/// 无法用「实现类型 → 服务类型」的纯类型注册表达。
/// </para>
/// </summary>
public static class BridgeParts {
    /// <summary>从 <see cref="WorkflowConfig"/> 提取 Bridge 配置。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>Bridge 配置。</returns>
    public static BridgeConfig CreateBridgeConfig(IServiceProvider services) =>
        services.GetRequiredService<WorkflowConfig>().Bridge;

    /// <summary>从 <see cref="WorkflowConfig"/> 提取子代理并发配置。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>子代理并发配置。</returns>
    public static SubAgentConcurrencyOptions CreateSubAgentConcurrencyOptions(IServiceProvider services) =>
        services.GetRequiredService<WorkflowConfig>().SubAgentConcurrency;

    /// <summary>从 <see cref="WorkflowConfig"/> 提取子代理存活配置。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>子代理存活配置。</returns>
    public static SubAgentLivenessOptions CreateSubAgentLivenessOptions(IServiceProvider services) =>
        services.GetRequiredService<WorkflowConfig>().SubAgentLiveness;

    /// <summary>
    /// 创建 Bridge 客户端 — 显式选择 <see cref="BridgeConfig"/> 版构造函数，避免 DI 在多个公开构造函数间歧义。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>Bridge 客户端实例。</returns>
    public static BridgeApiClient CreateBridgeApiClient(IServiceProvider services) =>
        new(
            services.GetService<BridgeConfig>(),
            services.GetService<BridgeApiOptions>(),
            services.GetService<ILogger<BridgeApiClient>>());

    /// <summary>从 <see cref="BridgeConfig"/> 生成传输配置。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>传输配置实例。</returns>
    public static TransportConfiguration CreateTransportConfiguration(IServiceProvider services) {
        var config = services.GetRequiredService<BridgeConfig>();
        return new TransportConfiguration {
            PreferredProtocol = config.Protocol,
            WebSocketEndpoint = config.WebSocketEndpoint,
            SseEndpoint = config.SseEndpoint,
            AutoReconnect = config.AutoReconnect,
            MaxReconnectAttempts = config.MaxReconnectAttempts
        };
    }
}
