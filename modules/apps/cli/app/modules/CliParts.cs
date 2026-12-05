namespace JoinCode.App.Modules;

/// <summary>
/// CLI 宿主工厂零件 — 供 <c>services/cli.yaml</c> 的 <c>factory:</c> 条目按名字引用（ADR 0183）。
/// <para>
/// 原先散落在 CliModule / PipeModule 里的装配 lambda 收进静态零件后，装配事实留在清单里，
/// 模块只负责场景入口与顺序。
/// </para>
/// </summary>
public static class CliParts {
    /// <summary>斜杠命令注册表 — 构造后一次性注册本程序集（jcc）生成的命令。</summary>
    /// <returns>已完成命令注册的注册表。</returns>
    public static ChatCommandRegistry CreateChatCommandRegistry() {
        var registry = new ChatCommandRegistry();
        GeneratedCommandRegistration.RegisterAllChatCommands(registry);
        return registry;
    }

    /// <summary>统一命令门面 — 归纳斜杠命令与 MCP 工具两个注册表。</summary>
    /// <param name="slash">斜杠命令注册表。</param>
    /// <param name="mcp">MCP 工具注册表。</param>
    /// <returns>命令门面。</returns>
    public static ICmdMap CreateCmdMap(ISlashCommandRegistry slash, IToolRegistry mcp) =>
        new CmdMap(slash, mcp);

    /// <summary>命令服务聚合 — 从容器取全部可选服务引用（原 CliModule 内联初始化体）。</summary>
    /// <param name="sp">容器。</param>
    /// <returns>命令服务聚合。</returns>
    public static CommandServices CreateCommandServices(IServiceProvider sp) {
        return new CommandServices {
            ChatService = sp.GetRequiredService<IChatService>(),
            CodeService = sp.GetRequiredService<ICodeService>(),
            PlanService = sp.GetRequiredService<IPlanService>(),
            FileSystem = sp.GetRequiredService<IFileSystem>(),
            ServiceProvider = sp,
            ToolRegistry = sp.GetService<IToolRegistry>(),
            CommandRegistry = sp.GetService<ChatCommandRegistry>(),
            GoalEngine = sp.GetService<IGoalEngine>(),
            GoalRegistry = sp.GetService<IGoalRegistry>(),
            CronTaskStore = sp.GetService<ICronTaskStore>(),
            SimpleModeService = sp.GetService<ISimpleModeService>(),
            BriefModeService = sp.GetService<IBriefModeService>(),
            HookConfigurationManager = sp.GetService<IHookConfigurationManager>(),
            PluginManager = sp.GetService<IPluginManager>(),
            BridgeClient = sp.GetService<BridgeClient>(),
            WorkflowConfig = sp.GetService<WorkflowConfig>(),
            ExecutionSettingsProvider = sp.GetService<IExecutionSettingsProvider>(),
            MemoryManagementService = sp.GetService<IMemoryManagementService>(),
            TaskService = sp.GetService<ITaskService>(),
            TodoService = sp.GetService<ITodoService>(),
            UsageTracker = sp.GetService<IUsageTracker>(),
            PermissionManager = sp.GetService<IAgentPermissionManager>(),
            ThinkingStore = sp.GetService<IThinkingStore>(),
            RateLimitTracker = sp.GetService<IRateLimitTracker>(),
            WorkflowTaskExecutor = sp.GetService<IWorkflowTaskExecutor>(),
            CostTracker = sp.GetService<Core.CostTracking.CostTracker>(),
            TokenStorage = sp.GetService<ITokenStorage>(),
            PkceGenerator = sp.GetService<IPkceGenerator>(),
            WorktreeService = sp.GetService<IAgentWorktreeService>(),
            ClipboardService = sp.GetService<IClipboardService>(),
            WorkspaceService = sp.GetService<IWorkspaceService>(),
            FileOperationTracker = sp.GetService<IFileOperationTracker>(),
            SessionTagService = sp.GetService<ISessionTagService>(),
            WebService = sp.GetService<IWebService>(),
        };
    }

    /// <summary>Bridge 管桥后台服务 — 可选路由注册器、桥接服务器与日志都从容器取。</summary>
    /// <param name="sp">容器。</param>
    /// <returns>管桥 HostedService。</returns>
    public static global::JoinCode.Pipe.BridgePipeHostedService CreateBridgePipeHostedService(IServiceProvider sp) =>
        new(
            sp.GetRequiredService<global::JoinCode.Pipe.BridgeHeartbeatService>(),
            sp.GetService<IPipeRouteRegistrar>(),
            sp.GetService<BridgeServer>(),
            sp.GetService<ILogger<global::JoinCode.Pipe.BridgePipeHostedService>>());
}
