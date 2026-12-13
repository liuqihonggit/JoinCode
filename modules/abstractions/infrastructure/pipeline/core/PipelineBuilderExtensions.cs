namespace Infrastructure.Pipeline;

/// <summary>
/// 管道构建器扩展方法 — 统一 Task/Stream 两种构建器的 Hook 解析逻辑
/// C# 无法从 CRTP 约束链推断 TContext，因此用两个显式重载 + 共享核心方法
/// </summary>
public static class PipelineBuilderExtensions {
    /// <summary>
    /// 为 Task 管道构建器附加 DI 解析的 Pre/Post Hook + 默认 onError 日志回调
    /// 当 builder 尚未设置 OnError 时，自动注入 ILogger 记录 Continue 中间件的异常
    /// </summary>
    public static PipelineBuilder<TContext> WithHooks<TContext>(
        this PipelineBuilder<TContext> builder, IServiceProvider sp) {
        ApplyHooks<TContext>(sp,
            hook => builder.WithPreHook(hook),
            hook => builder.WithPostHook(hook));
        ApplyDefaultOnError(builder, sp);
        return builder;
    }

    /// <summary>
    /// 为 Stream 管道构建器附加 DI 解析的 Pre/Post Hook + 默认 onError 日志回调
    /// </summary>
    public static StreamPipelineBuilder<TContext, TEvent> WithHooks<TContext, TEvent>(
        this StreamPipelineBuilder<TContext, TEvent> builder, IServiceProvider sp) {
        ApplyHooks<TContext>(sp,
            hook => builder.WithPreHook(hook),
            hook => builder.WithPostHook(hook));
        ApplyDefaultOnError(builder, sp);
        return builder;
    }

    /// <summary>
    /// 当 builder 尚未显式设置 OnError 时，自动注入默认的 ILogger 日志回调
    /// 确保 ErrorBehavior.Continue 的中间件异常被正确捕获和记录，而非静默穿透
    /// </summary>
    private static void ApplyDefaultOnError<TContext>(
        PipelineBuilderBase<TContext, PipelineBuilder<TContext>> builder, IServiceProvider sp) {
        if (builder.OnErrorHandler is not null)
            return;

        var logger = sp.GetService<ILogger<TContext>>();
        if (logger is null)
            return;

        builder.OnError((ctx, ex) => {
            LogContinueError(logger, "Pipeline", typeof(TContext).Name, ex);
        });
    }

    /// <summary>
    /// Stream 管道构建器的默认 onError 注入
    /// </summary>
    private static void ApplyDefaultOnError<TContext, TEvent>(
        PipelineBuilderBase<TContext, StreamPipelineBuilder<TContext, TEvent>> builder, IServiceProvider sp) {
        if (builder.OnErrorHandler is not null)
            return;

        var logger = sp.GetService<ILogger<TContext>>();
        if (logger is null)
            return;

        builder.OnError((ctx, ex) => {
            LogContinueError(logger, "StreamPipeline", typeof(TContext).Name, ex);
        });
    }

    /// <summary>
    /// 记录被 Continue 收口的中间件异常。
    /// <para>模型上游拒绝/超时属于用户可预期的失败：只在 Debug 记录完整堆栈，
    /// 避免默认 ConsoleLogger 把几十行堆栈打到用户终端；未知异常仍按 Error 记录。</para>
    /// </summary>
    private static void LogContinueError(ILogger logger, string pipelineName, string contextName, Exception ex) {
        if (PipelineErrorClassifier.IsExpectedUpstream(ex)) {
            logger.LogDebug(ex, "[{Pipeline}<{PipeName}>] Continue 中间件预期失败（已收敛）", pipelineName, contextName);
            return;
        }

        logger.LogError(ex, "[{Pipeline}<{PipeName}>] Continue 中间件异常被捕获", pipelineName, contextName);
    }

    private static void ApplyHooks<TContext>(
        IServiceProvider sp,
        Action<PipelinePreHookDelegate<TContext>> setPreHook,
        Action<PipelinePostHookDelegate<TContext>> setPostHook) {
        var preHooks = sp.GetServices<IPipelinePreHook<TContext>>().ToArray();
        if (preHooks.Length > 0) {
            setPreHook(async (ctx, ct) => {
                foreach (var hook in preHooks)
                    if (!await hook.InvokeAsync(ctx, ct).ConfigureAwait(false))
                        return false;
                return true;
            });
        }

        var postHooks = sp.GetServices<IPipelinePostHook<TContext>>().ToArray();
        if (postHooks.Length > 0) {
            setPostHook(async (ctx, ct) => {
                foreach (var hook in postHooks)
                    await hook.InvokeAsync(ctx, ct).ConfigureAwait(false);
            });
        }
    }
}