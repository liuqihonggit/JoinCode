namespace Core.DependencyInjection;

public static partial class ServiceRegistration {
    /// <summary>
    /// 注册 Brain 管道服务：上下文折叠执行器（<see cref="ContextFoldExecutor"/>）和聊天预处理器（<see cref="ChatPreprocessor"/>）。
    /// <para>
    /// ChatPreprocessor 包含 Analyze 和 Prepare 两条中间件管道，分别处理消息分析和准备阶段。
    /// 实际注册内容由 services/di.yaml 的工厂零件 <see cref="BrainParts"/> 声明（ADR 0183）。
    /// </para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddBrainPipelines(this IServiceCollection services) {
        // ChatContextOptions / IChatPreprocessor — 由 services/di.yaml 的工厂零件 BrainParts 声明（ADR 0183）
        return services;
    }
}
