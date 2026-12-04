
namespace Core.DependencyInjection;

public static partial class ServiceRegistration {
    /// <summary>
    /// 注册 MCP 服务：MemoryCache、工具注册表、工具评分配置、超图自定义超边、
    /// Agent 工具管道（<see cref="MiddlewarePipeline{AgentToolContext}"/>）、
    /// 工具执行管道（<see cref="MiddlewarePipeline{ToolExecutionContext}"/>，含 15 个中间件）。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>已注册服务的 <see cref="IServiceCollection"/> 实例。</returns>
    public static IServiceCollection AddMcpServices(this IServiceCollection services) {
        services.AddMemoryCache();

        // LocalToolRegistry, RemoteClientManager, ToolCacheManager, McpToolSyncBridge,
        // PermissionAwareToolExecutor, IMcpToolRegistry (ToolRegistryAdapter),
        // IElicitationHandler (InteractiveElicitationHandler) — 由清单声明驱动注册
        // 登记工具绑定工厂：每个 handler 一个方法组，纯登记（ldftn），不实例化、不 JIT，
        // 因此也不会加载 handler 所在程序集。真正的实例化推迟到该组工具第一次被调用。
        GeneratedToolHandlerRegistration_JoinCode_Composition.RegisterToolBindings();

        // 只注册标了 DiVisible 的 handler（被别处直接 GetService 注入的少数几个）。
        // 泛型 AddSingleton<T> 会在 JIT 时解析类型句柄，把 handler 程序集连同依赖链全部加载 —— 
        // 这是 152 个 DLL 无法延迟加载的主因，所以默认不注册，改由 ToolActivator 按需创建。
        GeneratedToolHandlerRegistration_JoinCode_Composition.AddMcpToolDispatchSingletons(services);

        // 注册 Composition 级别的工具注册委托，让 McpService 使用包含所有组件 Handler 的注册方法
        // ToolNameFilter 委托由 EngineApplicationBuilder.BuildHost 根据 SkipChatServices 注册
        // Func<...> 工具注册委托由 services/mcp.yaml 的工厂零件 McpParts 声明（ADR 0182）

        // 工具评分配置 — 从 WorkflowConfig.ToolExecution 提取
        services.AddSingleton(sp => {
            var config = sp.GetRequiredService<WorkflowConfig>();
            return config.ToolExecution.ToolScore.ToToolScoreConfig();
        });
        services.AddSingleton(sp => {
            var config = sp.GetRequiredService<WorkflowConfig>();
            return new HashSet<string>(config.ToolExecution.BlacklistedTools, StringComparer.OrdinalIgnoreCase);
        });
        services.AddSingleton(sp => {
            var config = sp.GetRequiredService<WorkflowConfig>();
            return new Dictionary<string, int>(config.ToolExecution.ToolPenalties, StringComparer.OrdinalIgnoreCase);
        });

        // 超图自定义超边 — 启动时从配置加载
        services.AddSingleton(sp => {
            var config = sp.GetRequiredService<WorkflowConfig>();
            return config.ToolExecution.CustomHyperedges;
        });

        // MiddlewarePipeline<AgentToolContext> — 数据驱动组装（AddDataDrivenPipelines 注册）
        // MiddlewarePipeline<ToolExecutionContext> — 数据驱动组装（AddDataDrivenPipelines 注册）

        // IToolExecutionGateway — 由清单声明驱动注册（PermissionAwareToolExecutor）
        // IToolCategoryProvider — 由清单声明驱动注册（GeneratedToolCategoryProvider）
        // PromptConfig — 由清单声明驱动注册（DI 构造函数接收 IToolCategoryProvider）

        return services;
    }

    /// <summary>
    /// 连接 MCP 工具同步桥：订阅 <see cref="RemoteClientManager"/> 的 ToolsListChanged/ResourcesListChanged/PromptsListChanged 事件，
    /// 转发到 <see cref="McpToolSyncBridge"/> 同步到 ChatContextManager。
    /// </summary>
    /// <param name="serviceProvider">已构建的 DI 服务提供者。</param>
    public static void WireMcpToolSyncBridge(this IServiceProvider serviceProvider) {
        var remoteClientManager = serviceProvider.GetRequiredService<RemoteClientManager>();
        var bridge = serviceProvider.GetRequiredService<McpToolSyncBridge>();

        remoteClientManager.ToolsListChanged += async (_, _) => {
            await bridge.OnToolsListChangedAsync().ConfigureAwait(false);
        };

        remoteClientManager.ResourcesListChanged += async (_, args) => {
            await bridge.OnResourcesListChangedAsync(args.ClientId, args.SyncResult).ConfigureAwait(false);
        };

        remoteClientManager.PromptsListChanged += async (_, args) => {
            await bridge.OnPromptsListChangedAsync(args.ClientId, args.SyncResult).ConfigureAwait(false);
        };
    }
}