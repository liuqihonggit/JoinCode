namespace Core.DependencyInjection;

/// <summary>
/// Bridge 管道组装的工厂零件（ADR 0182 批次⑤）——装配由 <c>services/bridge.yaml</c> 声明，这里只负责「怎么造」。
/// <para>
/// 服务类型是构造泛型（<c>MiddlewarePipeline&lt;V1BridgeInitContext&gt;</c>），清单 <c>id</c> 只比对
/// <c>&lt;</c> 之前的元数据名（ADR 0182 D7）；五条管道的中间件顺序仍然集中在各自的 <c>Create</c> 方法里。
/// </para>
/// </summary>
public static class BridgePipelineParts {
    /// <summary>V1 Bridge 初始化管道 — 洋葱模型：中间件顺序即注册顺序。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>V1 初始化管道。</returns>
    public static MiddlewarePipeline<V1BridgeInitContext> CreateV1InitPipeline(IServiceProvider sp) =>
        new PipelineBuilder<V1BridgeInitContext>()
            .Use(new TokenValidationMiddleware<V1BridgeInitContext>())
            .Use(sp.GetRequiredService<V1PerpetualPointerMiddleware>())
            .Use(sp.GetRequiredService<V1PerpetualSessionValidationMiddleware>())
            .Use(sp.GetRequiredService<V1EnvRegistrationMiddleware>())
            .Use(sp.GetRequiredService<V1SessionCreationMiddleware>())
            .Use(sp.GetRequiredService<V1PointerWriteMiddleware>())
            .Use(sp.GetRequiredService<V1WorkPollSetupMiddleware>())
            .OnError((ctx, ex) => {
                ctx.Logger?.LogError(ex, "Bridge v1 init step failed");
            })
            .Build();

    /// <summary>V2 Bridge 初始化管道 — 洋葱模型：中间件顺序即注册顺序。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>V2 初始化管道。</returns>
    public static MiddlewarePipeline<V2BridgeInitContext> CreateV2InitPipeline(IServiceProvider sp) =>
        new PipelineBuilder<V2BridgeInitContext>()
            .Use(new TokenValidationMiddleware<V2BridgeInitContext>())
            .Use(sp.GetRequiredService<V2CodeSessionMiddleware>())
            .Use(sp.GetRequiredService<V2CredentialsMiddleware>())
            .Use(sp.GetRequiredService<V2TransportSetupMiddleware>())
            .Use(sp.GetRequiredService<V2TokenRefreshAndCallbacksMiddleware>())
            .OnError((ctx, ex) => {
                ctx.Logger?.LogError(ex, "Bridge v2 init step failed");
            })
            .Build();

    /// <summary>Bridge HandleWork 管道 — 处理 Bridge 分配的工作任务。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>工作任务管道。</returns>
    public static MiddlewarePipeline<HandleWorkContext> CreateHandleWorkPipeline(IServiceProvider sp) =>
        new PipelineBuilder<HandleWorkContext>()
            .Use(sp.GetRequiredService<WorkAckMiddleware>())
            .Use(sp.GetRequiredService<WorkSecretDecodeMiddleware>())
            .Use(sp.GetRequiredService<WorkCapacityCheckMiddleware>())
            .Use(sp.GetRequiredService<WorkHealthcheckMiddleware>())
            .Use(sp.GetRequiredService<WorkCcrV2RegisterMiddleware>())
            .Use(sp.GetRequiredService<WorkWorktreeMiddleware>())
            .Use(sp.GetRequiredService<WorkSpawnMiddleware>())
            .Use(sp.GetRequiredService<WorkSessionTrackMiddleware>())
            .WithHooks(sp)
            .Build();

    /// <summary>Bridge Shutdown 管道 — 关闭 Bridge 时清理资源。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>关闭管道。</returns>
    public static MiddlewarePipeline<ShutdownContext> CreateShutdownPipeline(IServiceProvider sp) =>
        new PipelineBuilder<ShutdownContext>()
            .Use(sp.GetRequiredService<ShutdownCancelLoopMiddleware>())
            .Use(sp.GetRequiredService<ShutdownDeregisterMiddleware>())
            .Use(sp.GetRequiredService<ShutdownSubprocessesMiddleware>())
            .Use(sp.GetRequiredService<ShutdownClearPointerMiddleware>())
            .Use(sp.GetRequiredService<ShutdownArchiveMiddleware>())
            .WithHooks(sp)
            .Build();

    /// <summary>Bridge Run 管道 — Bridge 运行流程。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>运行管道。</returns>
    public static MiddlewarePipeline<BridgeRunContext> CreateRunPipeline(IServiceProvider sp) =>
        new PipelineBuilder<BridgeRunContext>()
            .Use(sp.GetRequiredService<RunValidationMiddleware>())
            .Use(sp.GetRequiredService<RunSpawnModeMiddleware>())
            .Use(sp.GetRequiredService<RunResumeMiddleware>())
            .WithHooks(sp)
            .Build();
}
