namespace Core.DependencyInjection;

/// <summary>
/// Brain 管道装配的工厂零件（ADR 0183 批次⑧）——装配由 services/di.yaml 声明，这里只负责「怎么造」。
/// </summary>
public static class BrainParts {
    /// <summary>Profile 切换订阅凭证 — 与 DataDrivenPipelineComposition 同口径，进程生命周期持有。</summary>
    private static readonly List<IDisposable> s_profileSubscriptions = [];

    /// <summary>
    /// 上下文折叠选项 — 用 <see cref="IFoldSummarizer"/> 等容器服务构造折叠执行器。
    /// </summary>
    /// <param name="services">容器。</param>
    /// <returns>聊天上下文选项。</returns>
    public static ChatContextOptions CreateChatContextOptions(IServiceProvider services) {
        var summarizer = services.GetRequiredService<IFoldSummarizer>();
        var notebookService = services.GetService<JoinCode.Abstractions.LLM.Chat.IContextArchiveService>();
        var foldLogger = services.GetService<ILogger<ContextFoldExecutor>>();
        var executor = new ContextFoldExecutor(summarizer, notebookService, foldLogger);
        return new ChatContextOptions {
            FoldExecutor = executor,
            MicrocompactService = services.GetService<Core.Context.Compact.IMicrocompactService>(),
        };
    }

    /// <summary>
    /// 延迟聊天预处理器 — 首次调用时才按 profile 解析两条 preprocess 链（TASK100 S9）。
    /// <para>DI 的 <c>AddSingleton&lt;T&gt;(Func&lt;IServiceProvider, T&gt;)</c> 没有 async 重载，注册阶段用延迟代理避免同步阻塞。</para>
    /// </summary>
    /// <param name="services">容器。</param>
    /// <returns>延迟代理。</returns>
    public static IChatPreprocessor CreateDeferredChatPreprocessor(IServiceProvider services) =>
        new DeferredChatPreprocessor(() => ResolveChatPreprocessorAsync(services));

    /// <summary>
    /// 构建 <see cref="ChatPreprocessor"/>：两条 preprocess 链都按 profile 解析（§25.3）。
    /// <para>
    /// 由 <see cref="DeferredChatPreprocessor"/> 在首次调用时 await 本方法 — DI 的
    /// <c>AddSingleton&lt;T&gt;(Func&lt;IServiceProvider, T&gt;)</c> 没有 async 重载，
    /// 注册阶段用延迟代理避免同步阻塞；装配失败在首次预处理时即暴露。
    /// </para>
    /// </summary>
    private static async Task<IChatPreprocessor> ResolveChatPreprocessorAsync(IServiceProvider sp) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var registry = sp.GetRequiredService<INodeRegistry>();
        var logger = sp.GetService<ILogger<ChatPreprocessor>>();
        var featureFlags = sp.GetService<IFeatureFlagService>();

        var analyzeMiddlewares = await ResolvePreprocessChainAsync(
            registry, profile, "preprocess-analyze-pipeline", featureFlags).ConfigureAwait(false);
        var prepareMiddlewares = await ResolvePreprocessChainAsync(
            registry, profile, "preprocess-prepare-pipeline", featureFlags).ConfigureAwait(false);

        var chatPreprocessor = new ChatPreprocessor(
            BuildPreprocessPipeline(analyzeMiddlewares, logger, "Analyze"),
            BuildPreprocessPipeline(prepareMiddlewares, logger, "Prepare"),
            sp.GetRequiredService<ISystemReminderManager>(),
            sp.GetRequiredService<IChatContextManager>(),
            logger);

        var profileManager = sp.GetRequiredService<IProfileManager>();
        var subscription = profileManager.SubscribeProfileSwitching(
            (_, target) => RebuildPreprocessAsync(chatPreprocessor, sp, target));
        s_profileSubscriptions.Add(subscription);
        return chatPreprocessor;
    }

    private static MiddlewarePipeline<PreprocessContext> BuildPreprocessPipeline(
        IReadOnlyList<IMiddleware<PreprocessContext>> middlewares,
        ILogger<ChatPreprocessor>? logger,
        string stage) {
        var builder = new PipelineBuilder<PreprocessContext>().UseRange(middlewares);
        if (logger is not null)
            builder.OnError((_, ex) => logger.LogError(ex, "[ChatPreprocessor.{Stage}] 中间件执行异常", stage));
        return builder.Build();
    }

    private static async ValueTask RebuildPreprocessAsync(
        ChatPreprocessor preprocessor, IServiceProvider sp, ResolvedProfile target) {
        var registry = sp.GetRequiredService<INodeRegistry>();
        var logger = sp.GetService<ILogger<ChatPreprocessor>>();
        var featureFlags = sp.GetService<IFeatureFlagService>();
        var analyzeMiddlewares = await ResolvePreprocessChainAsync(
            registry, target, "preprocess-analyze-pipeline", featureFlags).ConfigureAwait(false);
        var prepareMiddlewares = await ResolvePreprocessChainAsync(
            registry, target, "preprocess-prepare-pipeline", featureFlags).ConfigureAwait(false);
        preprocessor.Rebuild(
            BuildPreprocessPipeline(analyzeMiddlewares, logger, "Analyze"),
            BuildPreprocessPipeline(prepareMiddlewares, logger, "Prepare"));
    }

    /// <summary>
    /// 按 profile 解析一条 preprocess 阶段的中间件链。
    /// <para>
    /// 节点解析失败（工厂缺失 / 类型不匹配）时抛错而不是静默跳过 —— 与
    /// <c>DataDrivenPipelineComposition.ResolveMiddlewares</c> 保持同一口径（§24.2 的 C2）。
    /// </para>
    /// </summary>
    private static async Task<IReadOnlyList<IMiddleware<PreprocessContext>>> ResolvePreprocessChainAsync(
        INodeRegistry registry, ResolvedProfile profile, string consumerId, IFeatureFlagService? featureFlags) {
        if (!profile.Consumers.TryGetValue(consumerId, out var consumerConfig))
            throw new InvalidOperationException(
                $"消费点 '{consumerId}' 在 profile '{profile.Name}' 中不存在 —— " +
                "preprocess 的两条链现在由 profile 治理，缺声明等于整条链不装配。");

        var middlewares = await registry
            .GetServicesForConsumerAsync<IMiddleware<PreprocessContext>>(consumerId, profile, default, failFastOnMissing: true)
            .ConfigureAwait(false);

        // 声明数与解析数必须一致。feature flag 关闭、服务缺失（fail-closed）、
        // meta.required-capabilities 未满足的节点都由 registry 自行跳过（TASK097 §15 H3），
        // 计数口径必须与 registry 的过滤逻辑同源，否则「能力关闭」会被误判成「节点工厂缺失」。
        var declaredFlags = await Task.WhenAll(consumerConfig.Nodes
            .Where(node => NodeRegistry.RequiredCapabilitiesSatisfied(node, profile))
            .Select(async node => node.EnabledWhenFeatureFlag is null
                || (featureFlags is not null && await featureFlags.IsEnabledAsync(node.EnabledWhenFeatureFlag).ConfigureAwait(false))))
            .ConfigureAwait(false);
        var declared = declaredFlags.Count(static enabled => enabled);
        if (middlewares.Count != declared) {
            throw new InvalidOperationException(
                $"消费点 '{consumerId}' 声明了 {declared} 个中间件，实际只解析出 {middlewares.Count} 个 —— " +
                "节点工厂缺失或类型与消费点期望不符。宁可启动失败，也不要静默少一道中间件。");
        }

        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteLine(
            $"[ORDER] middleware {consumerId}: {string.Join(" > ", middlewares.Select(static m => m.GetType().Name))}");
        return middlewares;
    }
}
