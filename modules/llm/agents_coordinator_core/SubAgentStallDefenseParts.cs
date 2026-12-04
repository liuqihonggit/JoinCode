namespace Core.Agents.Coordinator.Liveness;

/// <summary>
/// 子代理卡死防护的工厂零件（ADR 0182）——装配由 services/llm.yaml 声明，这里只负责「怎么造」。
/// <para>
/// 三个组件都要用 <see cref="ILoggerFactory"/> 建分类日志器（构造参数是可空 <c>ILogger</c>，
/// 直接类型注册会退化成 null 日志器），因此以静态工厂零件暴露给清单。
/// </para>
/// </summary>
public static class SubAgentStallDefenseParts {
    /// <summary>创建存活扫描器（L2 检测）。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>存活扫描器实例。</returns>
    public static SubAgentLivenessScanner CreateLivenessScanner(IServiceProvider services) {
        return new SubAgentLivenessScanner(
            services.GetRequiredService<AgentStateMachine>(),
            services.GetRequiredService<IAgentLifecycleManager>(),
            services.GetRequiredService<IForkSubAgentManager>(),
            services.GetRequiredService<SubAgentLivenessOptions>(),
            services.GetService<ILoggerFactory>()?.CreateLogger<SubAgentLivenessScanner>());
    }

    /// <summary>创建激活动作（L3 干预）。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>激活动作实例。</returns>
    public static SubAgentActivator CreateActivator(IServiceProvider services) {
        return new SubAgentActivator(
            services.GetRequiredService<IAgentLifecycleManager>(),
            services.GetService<ILoggerFactory>()?.CreateLogger<SubAgentActivator>());
    }

    /// <summary>创建渐进式压缩器（L4 恢复）。</summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>渐进式压缩器实例。</returns>
    public static ProgressiveCompactor CreateCompactor(IServiceProvider services) {
        return new ProgressiveCompactor(
            services.GetRequiredService<IChatContextManager>(),
            services.GetService<ILoggerFactory>()?.CreateLogger<ProgressiveCompactor>());
    }
}
