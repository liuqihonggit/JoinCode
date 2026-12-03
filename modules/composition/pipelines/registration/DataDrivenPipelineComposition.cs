namespace JoinCode.Pipelines;

/// <summary>
/// 数据驱动管道组装 — 从 YAML Profile 配置组装管道
/// </summary>
public static partial class DataDrivenPipelineComposition {


    /// <summary>
    /// 解析自动整合触发器 —— Dream 插件尚未加载完成时返回 <c>null</c>（hook 降级为「永不触发」，下个回合重试）。
    /// </summary>
    /// <remarks>
    /// 不能只依赖 <c>GetService</c> 的「没注册」判定：构造过程本身也会抛（例如 <c>IChatClient</c> 缺失时
    /// <c>ChatCompletionClient</c> 激活失败）。这里同样兜住，理由与 hook 一致 —— 后台功能不许拖垮回合。
    /// </remarks>
    private static JoinCode.Dream.AutoDreamTrigger? ResolveAutoDreamTrigger(IServiceProvider sp) {
        // 解析本身也要进 try：「没注册」由 GetService 返回 null，但「注册了却激活失败」是抛出来的。
        try {
            var config = ResolveDreamService<JoinCode.Dream.AutoDreamConfig>(sp);
            var feature = ResolveDreamService<JoinCode.Dream.IDreamFeature>(sp);
            var scanner = ResolveDreamService<JoinCode.Dream.Services.ISessionScanner>(sp);
            if (config is null || feature is null || scanner is null) {
                return null;
            }

            return new JoinCode.Dream.AutoDreamTrigger(
                feature,
                scanner,
                config,
                @lock: ResolveDreamService<JoinCode.Dream.Services.ConsolidationLock>(sp),
                logger: sp.GetService<ILogger<JoinCode.Dream.AutoDreamTrigger>>());
        } catch (Exception ex) {
            Diag.WriteLine($"[DREAM-AUTO] hook disabled: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 解析 Dream 服务 —— 先查主容器，再降级到插件宿主自己的容器。
    /// </summary>
    /// <remarks>
    /// Dream 插件由 <c>McpInitModule</c> 后台加载，<c>DreamPlugin.LoadAsync</c> 的服务注册进
    /// <c>WorkflowPluginHost</c> 的**独立** <c>ServiceProvider</c>（<c>_pluginServices.BuildServiceProvider()</c>），
    /// 主容器构建完成后无法再看见它们。真机 <c>jcc -p</c> 实测：<c>[CAPS-PLUGIN] dream=load</c>，
    /// 但本方法每次 <c>GetService</c> 都拿 null，钩子永久停在「等待注册」，自动整合从不触发。
    /// 因此主容器取不到时必须回落到 <c>IPluginManager.GetWorkflowPlugin("Dream")</c> 的插件容器。
    /// </remarks>
    private static T? ResolveDreamService<T>(IServiceProvider sp) where T : class {
        var direct = sp.GetService<T>();
        if (direct is not null) {
            return direct;
        }

        var manager = sp.GetService<Core.Plugins.IPluginManager>();
        if (manager is null) {
            Diag.WriteLine($"[DREAM-AUTO] resolve: IPluginManager 缺失（{typeof(T).Name}）");
            return null;
        }

        if (manager.GetWorkflowPlugin(JoinCode.Dream.DreamPlugin.PluginName) is null) {
            Diag.WriteLine($"[DREAM-AUTO] resolve: 插件宿主缺失（{typeof(T).Name}），已加载=[{string.Join(",", manager.LoadedWorkflowPluginNames)}]");
            return null;
        }

        var fromPlugin = manager.GetWorkflowPlugin(JoinCode.Dream.DreamPlugin.PluginName)?.GetService<T>();
        if (fromPlugin is null) {
            Diag.WriteLine($"[DREAM-AUTO] resolve: 插件容器内缺失 {typeof(T).Name}");
        }
        return fromPlugin;
    }





    private const string QueryConsumerId = "query-pipeline";
    private const string QueryRateLimitNodeId = "query-rate-limit-mw";

    // 参数化查询节点以同一份表服务目录登记与运行期解析；重建直接使用事件给出的快照。
    private static readonly FrozenDictionary<string, Func<IServiceProvider, ResolvedProfile, IMiddleware<QueryMiddlewareContext>>> QueryParameterFactories =
        new Dictionary<string, Func<IServiceProvider, ResolvedProfile, IMiddleware<QueryMiddlewareContext>>>(StringComparer.Ordinal) {
            ["crash-snapshot-mw"] = (sp, profile) => CreateCrashSnapshot<QueryMiddlewareContext>(sp, QueryConsumerId, profile),
            [QueryRateLimitNodeId] = (sp, profile) => CreateRateLimit<QueryMiddlewareContext>(sp, QueryConsumerId, QueryRateLimitNodeId, 60, 60, profile),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>登记可由节点目录解析的默认工厂；实际查询装配显式传入目标 profile。</summary>
    private static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> BuildQueryParameterFactories() {
        foreach (var (nodeId, create) in QueryParameterFactories) {
            yield return F(NodeServiceResolver.CombineKey(QueryConsumerId, nodeId),
                sp => create(sp, sp.GetRequiredService<IProfileManager>().Current));
        }
    }

    /// <summary>组装查询链，并在 profile 切换时原子重建中间件委托，不替换引擎。</summary>
    private static MiddlewarePipeline<QueryMiddlewareContext> BuildQueryPipeline(IServiceProvider sp) {
        var manager = sp.GetRequiredService<IProfileManager>();
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        var loggingScope = new LoggingScopeMiddleware<QueryMiddlewareContext>(
            loggerFactory.CreateLogger<LoggingScopeMiddleware<QueryMiddlewareContext>>());

        // 保持旧 QueryEngine 的异常传播语义。通用 WithHooks 安装的 Continue 兜底会吞掉
        // 下游限流或核心异常（外层 CrashSnapshotMiddleware 会重新抛出该异常）。
        var pipeline = new MiddlewarePipeline<QueryMiddlewareContext>(ResolveChain(manager.Current));
        manager.ProfileSwitching += (_, target) => {
            pipeline.Rebuild(ResolveChain(target));
            return ValueTask.CompletedTask;
        };
        return pipeline;

        IEnumerable<IMiddleware<QueryMiddlewareContext>> ResolveChain(ResolvedProfile profile) =>
            ResolveMiddlewares<IMiddleware<QueryMiddlewareContext>>(sp, resolver, profile, QueryConsumerId, loggerFactory,
                    node => QueryParameterFactories.TryGetValue(node.Id, out var create) ? create(sp, profile) : null)
                .Prepend(loggingScope)
                .Append(QueryEngine.QueryCoreMiddleware.Instance);
    }

    /// <summary>
    /// 数据驱动构建 Task 管道 — 从 Profile 解析中间件列表，通过 INodeRegistry 解析实例
    /// </summary>
    private static MiddlewarePipeline<TContext> BuildTaskPipeline<TContext>(
        IServiceProvider sp, string consumerId,
        Func<TContext, bool>? shortCircuit = null,
        Func<TContext, ObjectId>? objectIdSelector = null) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();

        var middlewares = ResolveMiddlewares<IMiddleware<TContext>>(sp, resolver, profile, consumerId, loggerFactory);

        var builder = new PipelineBuilder<TContext>();

        if (objectIdSelector is not null)
            builder.WithLoggingScope(objectIdSelector, loggerFactory);
        else
            builder.WithLoggingScope(loggerFactory);

        if (shortCircuit is not null)
            builder.WithShortCircuit(shortCircuit);

        builder.UseRange(middlewares);
        builder.WithHooks(sp);

        return builder.Build();
    }

    /// <summary>
    /// 数据驱动构建 Stream 管道
    /// </summary>
    private static StreamMiddlewarePipeline<TContext, TEvent> BuildStreamPipeline<TContext, TEvent>(
        IServiceProvider sp, string consumerId) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();

        var middlewares = ResolveMiddlewares<IStreamMiddleware<TContext, TEvent>>(sp, resolver, profile, consumerId, loggerFactory);

        var builder = new StreamPipelineBuilder<TContext, TEvent>()
            .WithLoggingScope(loggerFactory)
            .UseRange(middlewares)
            .WithHooks(sp);

        return builder.Build();
    }

    /// <summary>
    /// 订阅 ProfileSwitching 事件 — Profile 切换后用新中间件列表重建 Task 管道（DSG050）
    /// </summary>
    private static MiddlewarePipeline<TContext> SubscribePipelineRebuild<TContext>(
        IServiceProvider sp, MiddlewarePipeline<TContext> pipeline, string consumerId) {
        var profileManager = sp.GetRequiredService<IProfileManager>();
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        profileManager.ProfileSwitching += (oldProfile, newProfile) => {
            var middlewares = ResolveMiddlewares<IMiddleware<TContext>>(sp, resolver, newProfile, consumerId, loggerFactory);
            pipeline.Rebuild(middlewares);
            return ValueTask.CompletedTask;
        };
        return pipeline;
    }

    /// <summary>
    /// 订阅 ProfileSwitching 事件 — Profile 切换后用新中间件列表重建 Stream 管道（DSG050）
    /// </summary>
    private static StreamMiddlewarePipeline<TContext, TEvent> SubscribeStreamPipelineRebuild<TContext, TEvent>(
        IServiceProvider sp, StreamMiddlewarePipeline<TContext, TEvent> pipeline, string consumerId) {
        var profileManager = sp.GetRequiredService<IProfileManager>();
        var resolver = sp.GetRequiredService<NodeServiceResolver>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        profileManager.ProfileSwitching += (oldProfile, newProfile) => {
            var middlewares = ResolveMiddlewares<IStreamMiddleware<TContext, TEvent>>(sp, resolver, newProfile, consumerId, loggerFactory);
            pipeline.Rebuild(middlewares);
            return ValueTask.CompletedTask;
        };
        return pipeline;
    }

    /// <summary>
    /// 从 Profile + NodeServiceResolver 解析中间件列表，解析失败时记录警告日志
    /// </summary>
    private static List<TMiddleware> ResolveMiddlewares<TMiddleware>(
        IServiceProvider sp, NodeServiceResolver resolver, ResolvedProfile profile, string consumerId,
        ILoggerFactory loggerFactory,
        Func<ResolvedNodeEntry, TMiddleware?>? resolveConfiguredNode = null)
        where TMiddleware : class {
        if (!profile.Consumers.TryGetValue(consumerId, out var consumerConfig))
            throw new InvalidOperationException($"Consumer '{consumerId}' not found in profile '{profile.Name}'");

        var logger = loggerFactory.CreateLogger("DataDrivenPipelineComposition");
        var result = new List<TMiddleware>();
        foreach (var nodeEntry in consumerConfig.Nodes.OrderBy(n => n.Priority)) {
            var configuredMiddleware = resolveConfiguredNode?.Invoke(nodeEntry);
            if (configuredMiddleware is not null) {
                result.Add(configuredMiddleware);
            } else if (resolver.TryResolve<TMiddleware>(consumerId, nodeEntry.Id, sp, out var middleware)) {
                result.Add(middleware);
            } else {
                // TASK100 S8（§24.2 / C2）：过去这里只记一条 Warning 就把中间件静默跳过 ——
                // 在安全域等于「少一道守卫」，现象是放行而非报错，最难查。
                // 现在升级为 fail-fast：消息里给出 consumer:nodeId 与期望类型，直接指向 profile 声明。
                var message =
                    $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 中间件装配失败: consumer='{consumerId}', node='{nodeEntry.Id}', " +
                    $"期望类型='{typeof(TMiddleware).Name}' — NodeServiceResolver 找不到匹配工厂。" +
                    "该节点已被 profile 声明但无法实例化（多半是新增 [NodeFactory] 后漏了运行期工厂，" +
                    "或工厂返回的类型与消费点期望不符）。";
                logger.LogError("{Message}", message);
                throw new InvalidOperationException(message);
            }
        }
        // 装配结果可观测：每个 pipeline 实际装上哪些中间件（打点只在 debug 日志下输出）。
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteLine(
            $"[ORDER] middleware {consumerId}: {string.Join(" > ", result.Select(static m => m.GetType().Name))}");
        return result;
    }

    /// <summary>工厂映射辅助方法</summary>
    private static KeyValuePair<string, Func<IServiceProvider, object>> F(string key, Func<IServiceProvider, object> factory)
        => new(key, factory);

    /// <summary>从 ResolvedProfile 中获取指定消费点中某个节点的 config 字段</summary>
    private static IReadOnlyDictionary<string, string> GetNodeConfig(
        ResolvedProfile profile, string consumerId, string nodeId) {
        if (!profile.Consumers.TryGetValue(consumerId, out var consumerConfig))
            return FrozenDictionary<string, string>.Empty;

        foreach (var node in consumerConfig.Nodes) {
            if (node.Id == nodeId)
                return node.Config;
        }

        return FrozenDictionary<string, string>.Empty;
    }

    /// <summary>从 YAML config 读取 pipeline-name，带默认值回退</summary>
    private static string GetPipelineName(ResolvedProfile profile, string consumerId) {
        var config = GetNodeConfig(profile, consumerId, "crash-snapshot-mw");
        return config.GetValueOrDefault("pipeline-name", consumerId);
    }

    /// <summary>创建 CrashSnapshotMiddleware 实例，pipelineName 从 YAML config 读取</summary>
    private static CrashSnapshotMiddleware<TContext> CreateCrashSnapshot<TContext>(
        IServiceProvider sp, string consumerId, ResolvedProfile? profile = null) {
        profile ??= sp.GetRequiredService<IProfileManager>().Current;
        var pipelineName = GetPipelineName(profile, consumerId);
        var store = sp.GetRequiredService<ICrashSnapshotStore>();
        return new CrashSnapshotMiddleware<TContext>(store, pipelineName);
    }

    /// <summary>创建 CrashSnapshotMiddleware 实例用于 ToolExecution 管道 — 含 isErrorSelector 和 errorMsgSelector</summary>
    private static CrashSnapshotMiddleware<ToolExecutionContext> CreateCrashSnapshotForToolExecution(
        IServiceProvider sp, string consumerId) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var pipelineName = GetPipelineName(profile, consumerId);
        var store = sp.GetRequiredService<ICrashSnapshotStore>();
        return new CrashSnapshotMiddleware<ToolExecutionContext>(
            store, pipelineName,
            contextExtractor: ctx => new CrashExecutionContext {
                ToolName = ctx.ToolName,
                OperationName = pipelineName,
            },
            isErrorSelector: ctx => ctx.Result?.IsError == true,
            errorMsgSelector: ctx => ctx.Result?.GetFirstText());
    }

    /// <summary>从 YAML config 读取 int 参数，带默认值回退</summary>
    private static int GetConfigInt(ResolvedProfile profile, string consumerId, string nodeId, string key, int defaultValue) {
        var config = GetNodeConfig(profile, consumerId, nodeId);
        return config.TryGetValue(key, out var value) && int.TryParse(value, out var result) ? result : defaultValue;
    }

    /// <summary>从 YAML config 读取秒数并转为 TimeSpan，带默认值回退</summary>
    private static TimeSpan GetConfigSeconds(ResolvedProfile profile, string consumerId, string nodeId, string key, int defaultSeconds) {
        var seconds = GetConfigInt(profile, consumerId, nodeId, key, defaultSeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>创建 FixedTimeoutMiddleware 实例，timeout 从 YAML config 读取</summary>
    private static FixedTimeoutMiddleware<TContext> CreateTimeout<TContext>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultSeconds) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var timeout = GetConfigSeconds(profile, consumerId, nodeId, "timeout-seconds", defaultSeconds);
        return new FixedTimeoutMiddleware<TContext>(timeout);
    }

    /// <summary>创建 FixedRateLimitMiddleware 实例，参数从 YAML config 读取</summary>
    private static FixedRateLimitMiddleware<TContext> CreateRateLimit<TContext>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultMaxRequests, int defaultWindowSeconds,
        ResolvedProfile? profile = null) {
        profile ??= sp.GetRequiredService<IProfileManager>().Current;
        var maxRequests = GetConfigInt(profile, consumerId, nodeId, "max-requests", defaultMaxRequests);
        var window = GetConfigSeconds(profile, consumerId, nodeId, "window-seconds", defaultWindowSeconds);
        return new FixedRateLimitMiddleware<TContext>(maxRequests, window);
    }

    /// <summary>创建 FixedStreamRateLimitMiddleware 实例，参数从 YAML config 读取</summary>
    private static FixedStreamRateLimitMiddleware<TContext, TEvent> CreateStreamRateLimit<TContext, TEvent>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultMaxRequests, int defaultWindowSeconds) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var maxRequests = GetConfigInt(profile, consumerId, nodeId, "max-requests", defaultMaxRequests);
        var window = GetConfigSeconds(profile, consumerId, nodeId, "window-seconds", defaultWindowSeconds);
        return new FixedStreamRateLimitMiddleware<TContext, TEvent>(maxRequests, window);
    }

    /// <summary>创建 FixedRetryMiddleware 实例，maxRetries 从 YAML config 读取</summary>
    private static FixedRetryMiddleware<TContext> CreateRetry<TContext>(
        IServiceProvider sp, string consumerId, string nodeId, int defaultMaxRetries,
        Func<Exception, bool> shouldRetry) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var maxRetries = GetConfigInt(profile, consumerId, nodeId, "max-retries", defaultMaxRetries);
        return new FixedRetryMiddleware<TContext>(maxRetries, shouldRetry);
    }

    /// <summary>创建 FixedCircuitBreakerMiddleware 实例，参数从 YAML config 读取</summary>
    private static FixedCircuitBreakerMiddleware<TContext> CreateCircuitBreaker<TContext>(
        IServiceProvider sp, string consumerId, string nodeId,
        int defaultFailureThreshold, int defaultOpenDurationSeconds) {
        var profile = sp.GetRequiredService<IProfileManager>().Current;
        var failureThreshold = GetConfigInt(profile, consumerId, nodeId, "failure-threshold", defaultFailureThreshold);
        var openDuration = GetConfigSeconds(profile, consumerId, nodeId, "open-duration-seconds", defaultOpenDurationSeconds);
        return new FixedCircuitBreakerMiddleware<TContext>(failureThreshold, openDuration);
    }
}
