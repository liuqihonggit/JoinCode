namespace JoinCode.Llm.DependencyInjection;


public static partial class ServiceRegistration {
    internal static readonly QueryServiceFactory s_factory = new();

    private static int s_providersRegistered;

    /// <summary>
    /// 确保默认供应商已注册到 s_factory — 幂等,DI 注册阶段和 LlmProvidersPlugin 加载时均可调用
    /// <para>解决 DI 解析 IQueryService 时插件尚未加载的时序问题(ADR 0098)</para>
    /// </summary>
    internal static void EnsureDefaultProvidersRegistered() {
        if (Interlocked.CompareExchange(ref s_providersRegistered, 1, 0) != 0) return;

        // TASK100 S3：清单只来自 LlmProviderNodes.All —— 这里与 LlmProvidersPlugin 曾各写一遍同一份表。
        foreach (var node in Api.LLM.QueryServices.Nodes.LlmProviderNodes.All) {
            s_factory.RegisterProvider(node.Kind, node.Create);
        }
        s_factory.RegisterDefault(
            (config, http, logger, fs, executor) => new OpenAIQueryService(config, http, logger, fs, executor));

        Diag.WriteLine($"[LLM] providers registered: {string.Join(", ", Api.LLM.QueryServices.Nodes.LlmProviderNodes.AllNodeIds)} (+ default)");
    }

    /// <summary>
    /// 撤销全部供应商注册并允许重新注册 — 插件卸载时调用，使「卸载 → 重新加载」真的可逆。
    /// </summary>
    internal static void ResetProviders() {
        foreach (var node in Api.LLM.QueryServices.Nodes.LlmProviderNodes.All) {
            s_factory.UnregisterProvider(node.Kind);
        }
        Interlocked.Exchange(ref s_providersRegistered, 0);
    }

    /// <summary>添加 LLM 服务到 DI 容器。</summary>
    /// <param name="services">服务集合。</param>
    /// <param name="providerConfig">供应商配置。</param>
    public static IServiceCollection AddLlmServices(
        this IServiceCollection services,
        ProviderConfig providerConfig) {
        EnsureDefaultProvidersRegistered();
        services.AddSingleton<IQueryService>(sp => CreateRoutedQueryService(sp, providerConfig));
        // 工厂本身也注册：成员级连接画像（DSG061）要按每成员自己的 ProviderConfig 创建服务，
        // 全局单例 IQueryService 满足不了「每成员不同端点」。
        services.AddSingleton<IQueryServiceFactory>(s_factory);

        return services;
    }

    /// <summary>添加 LLM 服务到 DI 容器（使用自定义查询服务）。</summary>
    /// <param name="services">服务集合。</param>
    /// <param name="customService">自定义查询服务实例。</param>
    public static IServiceCollection AddLlmServicesWithCustomQuery(
        this IServiceCollection services,
        IQueryService customService) {
        services.AddSingleton(customService);

        return services;
    }

    /// <summary>创建空内核（使用空查询服务）。</summary>
    public static IChatClient CreateEmptyKernel() {
        return new ChatClient(new EmptyQueryService());
    }

    /// <summary>
    /// 注册 Pipe 查询服务（通过命名管道与外部 LLM 服务通信）
    /// </summary>
    public static IServiceCollection AddPipeQueryService(
        this IServiceCollection services,
        PipeTransportConfig config,
        string? apiKey = null) {
        services.AddSingleton(config);
        services.AddSingleton<IQueryService>(sp => {
            var logger = sp.GetService<ILogger<Api.Chat.PipeQueryService>>();
            var inner = new Api.Chat.PipeQueryService(config, apiKey, logger);
            return WrapWithFallback(inner, sp);
        });

        return services;
    }

    /// <summary>
    /// 注册 Kernel 及其插件（支持 Pipe 端点）
    /// </summary>
    public static IServiceCollection AddKernelWithPlugins(
        this IServiceCollection services,
        ProviderConfig providerConfig,
        PipeTransportConfig? pipeEndpoint = null) {
        EnsureDefaultProvidersRegistered();
        // 工厂本身也要进容器：成员级连接画像（DSG061）按每成员自己的 ProviderConfig 创建服务，
        // 全局单例 IQueryService 满足不了「每成员不同端点」。重复注册无害（解析取最后一个）。
        services.AddSingleton<IQueryServiceFactory>(s_factory);
        if (pipeEndpoint != null) {
            services.AddPipeQueryService(pipeEndpoint, providerConfig.ApiKey);
        } else {
            // ADR 0170：非 pipe 路径一律套路由层 —— 运行期切供应商要换协议实现，而 IQueryService
            // 的引用不能换（17 处构造注入）。pipe 形态的请求由外部进程执行，没有「协议」可切。
            services.AddSingleton<IQueryService>(sp => CreateRoutedQueryService(sp, providerConfig));
        }

        return services;
    }

    /// <summary>
    /// 注册 Kernel 及其动态插件
    /// </summary>
    public static IServiceCollection AddKernelWithDynamicPlugins(
        this IServiceCollection services,
        ProviderConfig providerConfig) {
        return services;
    }

    /// <summary>
    /// 路由型装配（ADR 0170）：fallback 装饰器在外、路由层在内，重建的只是最里面的真实现。
    /// </summary>
    private static IQueryService CreateRoutedQueryService(IServiceProvider sp, ProviderConfig providerConfig) {
        var router = new Api.LLM.QueryServices.ProviderRoutingQueryService(
            providerConfig,
            cfg => CreateQueryServiceCore(sp, cfg),
            sp.GetService<ILogger<Api.LLM.QueryServices.ProviderRoutingQueryService>>());
        return WrapWithFallback(router, sp);
    }

    /// <summary>
    /// 按协议创建真实现（不套 fallback 装饰器）—— 路由层重建时复用这里。
    /// </summary>
    private static IQueryService CreateQueryServiceCore(IServiceProvider sp, ProviderConfig providerConfig) {
        // TASK100 S3：profile 的 llm-providers 声明是启用集合；未声明该协议就明确拒绝，
        // 而不是落到 default factory 把 A 协议的配置按 B 协议发出去。
        sp.GetService<Api.LLM.QueryServices.Nodes.LlmProviderDeclaration>()?.AssertEnabled(providerConfig.ProtocolKind);

        var logger = sp.GetService<ILogger<IQueryService>>();
        var fs = sp.GetService<IFileSystem>();
        var resilientExecutor = CreateLlmResilientExecutor(sp);
        var inner = s_factory.Create(providerConfig, logger: logger, fileSystem: fs, resilientExecutor: resilientExecutor);
        return inner;
    }

    /// <summary>
    /// 创建 LLM API 韧性执行器 — 超时+重试+熔断，受 JCC_RESILIENCE_ENABLED 控制
    /// <para>无人值守模式（CLAUDE_CODE_UNATTENDED_RETRY=1）：启用 6h 单次 cap + 30s 心跳 + 仅 429/529 无限重试</para>
    /// </summary>
    private static ResilientHttpExecutor? CreateLlmResilientExecutor(IServiceProvider sp) {
        var resilienceEnabled = Environment.GetEnvironmentVariable(JccEnvVar.ResilienceEnabled.ToValue()) is not "0";
        if (!resilienceEnabled) return null;

        var logger = sp.GetService<ILogger<ResilientHttpExecutor>>();
        var networkService = sp.GetService<INetworkConnectivityService>();
        var retryOptions = sp.GetService<IOptions<Infrastructure.Configuration.NetworkRetryOptions>>()?.Value;
        var isUnattended = IsUnattendedRetryEnabled();

        var retryConfig = retryOptions is not null
            ? retryOptions.ToRetryConfig(isUnattended)
            : new RetryConfig();
        retryConfig = DisableRetryWhenConfigured(retryConfig);
        retryConfig = ApplyLlmRetryOverrides(retryConfig, isUnattended, logger);
        var policy = BuildLlmResiliencePolicy(retryConfig, retryOptions, isUnattended);
        return new ResilientHttpExecutor(policy, logger, networkService);
    }

    private static RetryConfig DisableRetryWhenConfigured(RetryConfig retryConfig) {
        // JCC_DISABLE_RETRY=true 时禁用 ResilientHttpExecutor 层重试（QueryEngine.IsRetryable 已检查此开关，
        // 但 ResilientHttpExecutor 有独立重试循环，需在此设置 ShouldRetry 委托才能生效）
        if (Environment.GetEnvironmentVariable(JccEnvVar.DisableRetry.ToValue()) is { } disableRetryVal
            && (disableRetryVal.Equals("true", StringComparison.OrdinalIgnoreCase) || disableRetryVal == "1")) {
            return new RetryConfig {
                MaxRetries = 0,
                BaseDelay = retryConfig.BaseDelay,
                MaxDelay = retryConfig.MaxDelay,
                Strategy = retryConfig.Strategy,
                ShouldRetry = _ => false,
                TotalBudget = retryConfig.TotalBudget,
                PauseBudgetOnNetworkUnavailable = retryConfig.PauseBudgetOnNetworkUnavailable,
                RetryAfterExtractor = retryConfig.RetryAfterExtractor,
                SingleDelayCap = retryConfig.SingleDelayCap,
                HeartbeatInterval = retryConfig.HeartbeatInterval,
                HeartbeatCallback = retryConfig.HeartbeatCallback,
                TransientErrorPredicate = retryConfig.TransientErrorPredicate,
            };
        }
        return retryConfig;
    }

    private static RetryConfig ApplyLlmRetryOverrides(
        RetryConfig retryConfig, bool isUnattended, ILogger<ResilientHttpExecutor>? logger) {
        // 交互式模式：无 TotalBudget，走 MaxRetries 有限重试（避免用户长时间等待）
        // 无人值守模式：有 TotalBudget + TransientErrorPredicate，容量错误无限重试直到预算耗尽
        return new RetryConfig {
            MaxRetries = retryConfig.MaxRetries,
            BaseDelay = retryConfig.BaseDelay,
            MaxDelay = retryConfig.MaxDelay,
            Strategy = retryConfig.Strategy,
            ShouldRetry = retryConfig.ShouldRetry,
            TotalBudget = retryConfig.TotalBudget,
            PauseBudgetOnNetworkUnavailable = retryConfig.PauseBudgetOnNetworkUnavailable,
            RetryAfterExtractor = ExtractRetryAfterFromException,
            SingleDelayCap = retryConfig.SingleDelayCap,
            HeartbeatInterval = retryConfig.HeartbeatInterval,
            HeartbeatCallback = isUnattended
                ? (ex, remaining, attempt) =>
                    logger?.LogWarning("[LLM:UNATTENDED] 重试等待 {RemainingMs:F0}ms (尝试 {Attempt}) | {ExType}: {Message}",
                        remaining.TotalMilliseconds, attempt, ex.GetType().Name, ex.Message)
                : retryConfig.HeartbeatCallback,
            TransientErrorPredicate = isUnattended ? IsTransientCapacityError : null,
        };
    }

    private static ResiliencePolicy BuildLlmResiliencePolicy(
        RetryConfig retryConfig, Infrastructure.Configuration.NetworkRetryOptions? retryOptions, bool isUnattended) {
        var defaultPolicy = ResiliencePolicy.LlmDefault("LLM");
        var defaultRetry = defaultPolicy.Retry ?? new RetryConfig { MaxRetries = 3, BaseDelay = FeatureFlagCatalog.GetTimeSpan("ServiceRegistration.BaseDelayMs"), MaxDelay = FeatureFlagCatalog.GetTimeSpan("ServiceRegistration.MaxDelayMs") };
        return retryOptions is not null
            ? new ResiliencePolicy {
                Name = "LLM",
                OperationTimeout = FeatureFlagCatalog.GetTimeSpan("ServiceRegistration.OperationTimeoutMs"),
                Retry = retryConfig,
            }
            : new ResiliencePolicy {
                Name = defaultPolicy.Name,
                TotalTimeout = defaultPolicy.TotalTimeout,
                OperationTimeout = defaultPolicy.OperationTimeout,
                Retry = new RetryConfig {
                    MaxRetries = defaultRetry.MaxRetries,
                    BaseDelay = defaultRetry.BaseDelay,
                    MaxDelay = defaultRetry.MaxDelay,
                    Strategy = defaultRetry.Strategy,
                    ShouldRetry = defaultRetry.ShouldRetry,
                    TotalBudget = defaultRetry.TotalBudget,
                    PauseBudgetOnNetworkUnavailable = defaultRetry.PauseBudgetOnNetworkUnavailable,
                    RetryAfterExtractor = defaultRetry.RetryAfterExtractor,
                    SingleDelayCap = defaultRetry.SingleDelayCap,
                    HeartbeatInterval = defaultRetry.HeartbeatInterval,
                    HeartbeatCallback = defaultRetry.HeartbeatCallback,
                    TransientErrorPredicate = isUnattended ? IsTransientCapacityError : null,
                },
                CircuitBreaker = defaultPolicy.CircuitBreaker,
                HealthCheck = defaultPolicy.HealthCheck,
            };
    }

    /// <summary>
    /// 无人值守重试是否启用 — 对齐基准 withRetry.ts:100-104 isPersistentRetryEnabled
    /// <para>环境变量 CLAUDE_CODE_UNATTENDED_RETRY=1/true 启用</para>
    /// </summary>
    private static bool IsUnattendedRetryEnabled() =>
        Environment.GetEnvironmentVariable("CLAUDE_CODE_UNATTENDED_RETRY") is { } val
        && (val.Equals("true", StringComparison.OrdinalIgnoreCase) || val == "1");

    /// <summary>
    /// 判断是否为容量错误（429/529）— 对齐基准 withRetry.ts:106-110 isTransientCapacityError
    /// <para>检查 ApiException 和 HttpRequestException 两种异常类型：
    /// ResilientHttpExecutor.CheckResponseStatusAsync 抛 HttpRequestException（非 ApiException），
    /// 若只检查 ApiException 会漏判，导致 429/529 走 MaxRetries 有限重试而非无限重试。</para>
    /// </summary>
    private static bool IsTransientCapacityError(Exception ex) =>
        ex is ApiException api && (api.StatusCode == 429 || api.StatusCode == 529)
        || ex is HttpRequestException http && (int?)http.StatusCode is 429 or 529;

    /// <summary>
    /// 从异常 Data 字典提取 Retry-After 毫秒数。
    /// <para>ResilientHttpExecutor.CheckResponseStatusAsync 将 Retry-After 头解析后存入 HttpRequestException.Data["RetryAfterMs"]。</para>
    /// </summary>
    private static TimeSpan? ExtractRetryAfterFromException(Exception ex) {
        if (ex is HttpRequestException { Data.Count: > 0 } http && http.Data["RetryAfterMs"] is long ms) {
            return TimeSpan.FromMilliseconds(ms);
        }
        return null;
    }

    /// <summary>
    /// 用 StreamingFallbackDecorator + BufferedStreamingDecorator 包装内部 QueryService
    /// 对齐 TS: queryModelWithStreaming + queryModelWithoutStreaming 双路径架构
    /// </summary>
    private static IQueryService WrapWithFallback(IQueryService inner, IServiceProvider sp) {
        var config = StreamingFallbackConfig.FromEnvironment();
        var logger = sp.GetService<ILogger<StreamingFallbackDecorator>>();

        var envVal = Environment.GetEnvironmentVariable(JccEnvVar.DisableStreamingFallback.ToValue());
        logger?.LogInformation("[FALLBACK] 流式回退配置: 已启用={Enabled}, JCC_DISABLE_STREAMING_FALLBACK={EnvVal}", config.Enabled, envVal ?? "(未设置)");

        var withFallback = new StreamingFallbackDecorator(inner, config, logger);
        var withBufferedStreaming = new BufferedStreamingDecorator(withFallback, logger);

        return withBufferedStreaming;
    }
}