namespace JoinCode.Cli;

/// <summary>
/// 引擎服务上下文 — 聚合所有可选服务引用（ADR 0143 改名批次：CliServiceContext→EngineServiceContext，
/// 迁移自 cli 宿主，命名空间保持 JoinCode.Cli 跨程序集兼容）
/// </summary>
public sealed record EngineServiceContext {
    /// <summary>核心服务集合 — 与 CommandServices 共享的 23 个可选服务。</summary>
    public CoreServiceSet Core { get; init; } = new();

    /// <summary>Dream 任务注册表 — 管理后台 Dream 任务</summary>
    public JoinCode.Dream.Persistence.IDreamTaskRegistry? DreamTaskRegistry { get; init; }
    /// <summary>会话记录服务 — 转录对话历史到外部存储</summary>
    public ITranscriptService? TranscriptService { get; init; }
    /// <summary>快速模式服务 — 低延迟响应模式下的会话处理</summary>
    public IFastModeService? FastModeService { get; init; }
    /// <summary>
    /// 从 DI 容器解析所有可选服务
    /// <para>
    /// TASK100 S4：可选能力（goal/todo/task/cron/memdir/dream）不再无条件解析 ——
    /// 由 profile 消费点 <c>capabilities</c>（contract: capability）决定。
    /// TASK169 P4：哪个字段受哪个能力门控改由 <c>resources/composition/capabilities.yaml</c> 的
    /// <c>context</c> 声明决定，这里不再逐个写布尔量；未启用能力对应字段解析为 <see langword="null"/>，
    /// 消费方因此天然走「能力不可用」分支，而不是拿到一个能用的服务却假装它不存在。
    /// </para>
    /// </summary>
    public static EngineServiceContext FromServiceProvider(
        IServiceProvider? sp,
        IGoalEngine? goalEngine = null,
        IGoalRegistry? goalRegistry = null,
        ICronTaskStore? cronTaskStore = null,
        BridgeClient? bridgeClient = null,
        WorkflowConfig? workflowConfig = null) {
        var capabilities = sp?.GetService<Composition.NodeRegistry.CapabilitySet>()
            ?? Composition.NodeRegistry.CapabilitySet.AllEnabled;
        // 真机可见：配置到底生效了没，不该靠读 yaml 猜。
        Diag.WriteLine($"[CAPS] {capabilities.Describe()}");

        var enabledFields = CapabilityManifest.Current.EnabledContextFields(capabilities);

        var context = new EngineServiceContext {
            Core = new CoreServiceSet {
                GoalEngine = enabledFields.Contains(nameof(CoreServiceSet.GoalEngine)) ? goalEngine : null,
                GoalRegistry = enabledFields.Contains(nameof(CoreServiceSet.GoalRegistry)) ? goalRegistry ?? sp?.GetService<IGoalRegistry>() : null,
                CronTaskStore = enabledFields.Contains(nameof(CoreServiceSet.CronTaskStore)) ? cronTaskStore : null,
                BridgeClient = bridgeClient,
                WorkflowConfig = workflowConfig,
                SimpleModeService = sp?.GetService<ISimpleModeService>(),
                BriefModeService = sp?.GetService<IBriefModeService>(),
                HookConfigurationManager = sp?.GetService<IHookConfigurationManager>(),
                PluginManager = sp?.GetService<IPluginManager>(),
                ExecutionSettingsProvider = sp?.GetService<IExecutionSettingsProvider>(),
                MemoryManagementService = enabledFields.Contains(nameof(CoreServiceSet.MemoryManagementService)) ? sp?.GetService<IMemoryManagementService>() : null,
                TaskService = enabledFields.Contains(nameof(CoreServiceSet.TaskService)) ? sp?.GetService<ITaskService>() : null,
                TodoService = enabledFields.Contains(nameof(CoreServiceSet.TodoService)) ? sp?.GetService<ITodoService>() : null,
                UsageTracker = sp?.GetService<IUsageTracker>(),
                PermissionManager = sp?.GetService<IAgentPermissionManager>(),
                ServiceProvider = sp,
                ThinkingStore = sp?.GetService<IThinkingStore>(),
                RateLimitTracker = sp?.GetService<IRateLimitTracker>(),
                WorkflowTaskExecutor = sp?.GetService<IWorkflowTaskExecutor>(),
                ClipboardService = sp?.GetService<IClipboardService>(),
                WorkspaceService = sp?.GetService<IWorkspaceService>(),
                FileOperationTracker = sp?.GetService<IFileOperationTracker>(),
            },
            DreamTaskRegistry = enabledFields.Contains(nameof(DreamTaskRegistry)) ? sp?.GetService<JoinCode.Dream.Persistence.IDreamTaskRegistry>() : null,
            TranscriptService = sp?.GetService<ITranscriptService>(),
            FastModeService = sp?.GetService<IFastModeService>(),
        };

        // 真机取证：能力关掉后字段确实为 null（不是「YAML 写了但没人读」）。
        Diag.WriteLine($"[CAPS-CTX] goal={(context.Core.GoalEngine is null ? "null" : "on")} todo={(context.Core.TodoService is null ? "null" : "on")} task={(context.Core.TaskService is null ? "null" : "on")} cron={(context.Core.CronTaskStore is null ? "null" : "on")} memdir={(context.Core.MemoryManagementService is null ? "null" : "on")} dream={(context.DreamTaskRegistry is null ? "null" : "on")}");
        return context;
    }
}