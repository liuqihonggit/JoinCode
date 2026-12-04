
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
        services.AddSingleton<Func<IMcpToolRegistry, IServiceProvider, CancellationToken, Task<IMcpToolRegistry>>>(
            async (registry, sp, ct) => {
                var toolFilter = sp.GetService<Func<string, bool>>();
                // TASK100 S4 收尾：能力声明同时治理工具表 —— 关掉 todo 不该只剩「服务为 null 但工具还在」。
                // 两个过滤条件是「与」：既有的 CLI 过滤（SkipChatServices 只留 gh_*）不能被能力门禁绕过，
                // 反过来也一样。两者都全开时返回 null，让生成代码走「不过滤」快路径（零回归）。
                var gate = sp.GetService<ToolCapabilityGate>();
                var effectiveFilter = ComposeToolFilter(toolFilter, gate);
                Diag.WriteLine($"[TOOL-GATE] {gate?.Describe() ?? "gate=absent"} filter={(effectiveFilter is null ? "none" : "active")}");
                var sw = PerfTimer.Start($"  RegisterAll (filter={effectiveFilter is not null})");
                IMcpToolRegistry result;
                if (UseEagerToolRegistration()) {
                    // NativeAOT / 排障：走生成器的强类型全量注册（会一次性解析全部 handler）
                    result = await GeneratedToolHandlerRegistration_JoinCode_Composition
                        .RegisterAllMcpToolDispatchAsync(registry, sp, ct, effectiveFilter).ConfigureAwait(false);
                } else {
                    // 默认路径：只把工具「描述」装进表（纯数据，零 handler 加载），
                    // handler 由 LazyToolHandler 在首次调用该工具时按类型名激活。
                    var tools = GeneratedToolHandlerRegistration_JoinCode_Composition.BuildLazyToolHandlers(sp, ct);
                    if (effectiveFilter is not null)
                        tools = tools.Where(h => effectiveFilter(h.Name)).ToList();
                    PerfTimer.Mark($"  惰性工具表: {tools.Count} 个");
                    await registry.RegisterToolsBatchAsync(tools, ct).ConfigureAwait(false);
                    result = registry;

                    if (string.Equals(Environment.GetEnvironmentVariable("JCC_TOOL_SELFTEST"), "1", StringComparison.Ordinal)) {
                        // 惰性化把「handler 依赖缺失」推迟到调用期，排障时需要一次可见的全量探测。
                        // 先记程序集数（此时 handler 均未激活），再激活 —— 两个数字之差就是「被推迟加载」的规模。
                        Console.Error.WriteLine($"[TOOL-SELFTEST] 工具表构建后已加载程序集 {AppDomain.CurrentDomain.GetAssemblies().Length} 个");
                        var report = JoinCode.Abstractions.Tools.ToolBindingHub.VerifyAll(sp, ct);
                        Console.Error.WriteLine($"[TOOL-SELFTEST] 可激活 {report.Activated}/{report.Total} 个 handler 绑定");
                        Console.Error.WriteLine($"[TOOL-SELFTEST] 全部激活后已加载程序集 {AppDomain.CurrentDomain.GetAssemblies().Length} 个");
                        foreach (var failure in report.Failures)
                            Console.Error.WriteLine($"[TOOL-SELFTEST] ✗ {failure}");
                    }
                }
                sw?.Stop();
                return result;
            });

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
    /// 组合两个工具过滤条件（CLI 层与能力层）—— 二者是「与」关系，任一层不放行即不注册。
    /// <para>
    /// 都全开时返回 <see langword="null"/>：生成代码据此走「不过滤」快路径，
    /// 未配置能力裁剪的宿主因此与改动前逐字节等价。
    /// </para>
    /// </summary>
    /// <param name="cliFilter">既有 CLI 过滤（如 <c>SkipChatServices</c> 只留 <c>gh_*</c>）；可为 <see langword="null"/>。</param>
    /// <param name="gate">能力门禁；为 <see langword="null"/> 表示宿主未装配能力视图。</param>
    /// <returns>组合后的过滤委托；无需过滤时为 <see langword="null"/>。</returns>
    private static Func<string, bool>? ComposeToolFilter(Func<string, bool>? cliFilter, ToolCapabilityGate? gate) {
        if (gate is null || !gate.HasActiveFilter)
            return cliFilter;

        var activeGate = gate;
        if (cliFilter is null)
            return activeGate.IsToolEnabled;

        return name => cliFilter(name) && activeGate.IsToolEnabled(name);
    }

    /// <summary>
    /// 是否需要走「强类型全量注册」路径。
    /// </summary>
    /// <remarks>
    /// 惰性路径依赖运行期的 handler 激活（<c>ActivatorUtilities</c>），
    /// NativeAOT 下反射元数据被裁剪、动态代码不可用，只能退回生成器的强类型注册。
    /// <c>JCC_EAGER_TOOL_REGISTRATION=1</c> 用于对照排障：怀疑某个工具在惰性路径下行为不同时，
    /// 打开它即可回到改动前的语义。
    /// </remarks>
    /// <returns>应走强类型注册时为 <see langword="true"/>。</returns>
    private static bool UseEagerToolRegistration() {
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            return true;

        return string.Equals(
            Environment.GetEnvironmentVariable("JCC_EAGER_TOOL_REGISTRATION"),
            "1",
            StringComparison.Ordinal);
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