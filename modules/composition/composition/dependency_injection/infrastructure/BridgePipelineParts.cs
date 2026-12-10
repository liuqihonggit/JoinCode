namespace Core.DependencyInjection;

/// <summary>
/// Bridge 管道组装的稳定方法名 — 服务清单（<c>services/bridge.yaml</c>）引用这里的工厂方法。
/// <para>
/// 中间件顺序的唯一真相是 <c>resources/composition/pipelines/bridge.yaml</c>；具体 <c>.Use(...)</c> 链
/// 由源生成器 BridgePipelineGenerator 展开为 <c>BridgePipelinePlans</c>。本类只做一层具名转发：
/// 服务清单生成器需要编译期能看到真实方法符号，不能直接引用另一个生成器的产出。
/// </para>
/// </summary>
public static class BridgePipelineParts {
    /// <summary>V1 Bridge 初始化管道（顺序见 YAML）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>V1 初始化管道。</returns>
    public static MiddlewarePipeline<V1BridgeInitContext> CreateV1InitPipeline(IServiceProvider sp) =>
        BridgePipelinePlans.CreateV1InitPipeline(sp);

    /// <summary>V2 Bridge 初始化管道（顺序见 YAML）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>V2 初始化管道。</returns>
    public static MiddlewarePipeline<V2BridgeInitContext> CreateV2InitPipeline(IServiceProvider sp) =>
        BridgePipelinePlans.CreateV2InitPipeline(sp);

    /// <summary>Bridge HandleWork 管道（顺序见 YAML）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>工作任务管道。</returns>
    public static MiddlewarePipeline<HandleWorkContext> CreateHandleWorkPipeline(IServiceProvider sp) =>
        BridgePipelinePlans.CreateHandleWorkPipeline(sp);

    /// <summary>Bridge Shutdown 管道（顺序见 YAML）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>关闭管道。</returns>
    public static MiddlewarePipeline<ShutdownContext> CreateShutdownPipeline(IServiceProvider sp) =>
        BridgePipelinePlans.CreateShutdownPipeline(sp);

    /// <summary>Bridge Run 管道（顺序见 YAML）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>运行管道。</returns>
    public static MiddlewarePipeline<BridgeRunContext> CreateRunPipeline(IServiceProvider sp) =>
        BridgePipelinePlans.CreateRunPipeline(sp);
}