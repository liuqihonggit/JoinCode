namespace JoinCode.Cli;

/// <summary>
/// 引擎服务上下文 — 聚合所有可选服务引用（ADR 0143 改名批次：CliServiceContext→EngineServiceContext，
/// 迁移自 cli 宿主，命名空间保持 JoinCode.Cli 跨程序集兼容）
/// </summary>
public sealed record EngineServiceContext {
    /// <summary>核心服务集合 — 与 CommandServices 共享的 23 个可选服务。</summary>
    public CoreServiceSet Core { get; init; } = new();

    // === Core 转发属性（能力清单 capabilities.yaml 的 context 字段契约要求顶层公开属性）===
    /// <summary>DI 服务提供者。</summary>
    public IServiceProvider? ServiceProvider => Core.ServiceProvider;
    /// <summary>目标引擎。</summary>
    public IGoalEngine? GoalEngine => Core.GoalEngine;
    /// <summary>目标注册表。</summary>
    public IGoalRegistry? GoalRegistry => Core.GoalRegistry;
    /// <summary>定时任务存储。</summary>
    public ICronTaskStore? CronTaskStore => Core.CronTaskStore;
    /// <summary>桥接客户端。</summary>
    public BridgeClient? BridgeClient => Core.BridgeClient;
    /// <summary>工作流配置。</summary>
    public WorkflowConfig? WorkflowConfig => Core.WorkflowConfig;
    /// <summary>简单模式服务。</summary>
    public ISimpleModeService? SimpleModeService => Core.SimpleModeService;
    /// <summary>简洁模式服务。</summary>
    public IBriefModeService? BriefModeService => Core.BriefModeService;
    /// <summary>钩子配置管理器。</summary>
    public IHookConfigurationManager? HookConfigurationManager => Core.HookConfigurationManager;
    /// <summary>插件管理器。</summary>
    public IPluginManager? PluginManager => Core.PluginManager;
    /// <summary>执行设置提供者。</summary>
    public IExecutionSettingsProvider? ExecutionSettingsProvider => Core.ExecutionSettingsProvider;
    /// <summary>内存管理服务。</summary>
    public IMemoryManagementService? MemoryManagementService => Core.MemoryManagementService;
    /// <summary>任务服务。</summary>
    public ITaskService? TaskService => Core.TaskService;
    /// <summary>待办服务。</summary>
    public ITodoService? TodoService => Core.TodoService;
    /// <summary>用量追踪器。</summary>
    public IUsageTracker? UsageTracker => Core.UsageTracker;
    /// <summary>权限管理器。</summary>
    public IAgentPermissionManager? PermissionManager => Core.PermissionManager;
    /// <summary>思考存储。</summary>
    public IThinkingStore? ThinkingStore => Core.ThinkingStore;
    /// <summary>速率限制追踪器。</summary>
    public IRateLimitTracker? RateLimitTracker => Core.RateLimitTracker;
    /// <summary>工作流任务执行器。</summary>
    public IWorkflowTaskExecutor? WorkflowTaskExecutor => Core.WorkflowTaskExecutor;
    /// <summary>剪贴板服务。</summary>
    public IClipboardService? ClipboardService => Core.ClipboardService;
    /// <summary>工作区服务。</summary>
    public IWorkspaceService? WorkspaceService => Core.WorkspaceService;
    /// <summary>文件操作追踪器。</summary>
    public IFileOperationTracker? FileOperationTracker => Core.FileOperationTracker;
    /// <summary>会话标签服务。</summary>
    public ISessionTagService? SessionTagService => Core.SessionTagService;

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