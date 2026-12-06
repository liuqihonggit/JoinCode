namespace JoinCode.ChatCommands;

/// <summary>
/// 命令服务容器 — 聚合所有可选服务引用，从 ChatCommandContext 中拆分
/// </summary>
public sealed class CommandServices {
    /// <summary>核心服务集合 — 与 EngineServiceContext 共享的 23 个可选服务。</summary>
    public CoreServiceSet Core { get; set; } = new();

    /// <summary>DI 服务提供者</summary>
    public IServiceProvider? ServiceProvider { get => Core.ServiceProvider; init => Core = Core with { ServiceProvider = value }; }

    /// <summary>聊天服务</summary>
    public required IChatService ChatService { get; init; }

    /// <summary>代码服务</summary>
    public required ICodeService CodeService { get; init; }

    /// <summary>计划服务</summary>
    public required IPlanService PlanService { get; init; }

    /// <summary>工具注册表</summary>
    public IToolRegistry? ToolRegistry { get; init; }

    /// <summary>命令注册表</summary>
    public ChatCommandRegistry? CommandRegistry { get; init; }

    /// <summary>成本追踪器</summary>
    public Core.CostTracking.CostTracker? CostTracker { get; init; }

    /// <summary>Worktree 服务</summary>
    public IAgentWorktreeService? WorktreeService { get; init; }

    /// <summary>Token 存储</summary>
    public ITokenStorage? TokenStorage { get; init; }

    /// <summary>PKCE 生成器</summary>
    public IPkceGenerator? PkceGenerator { get; init; }

    /// <summary>目标引擎</summary>
    public IGoalEngine? GoalEngine { get => Core.GoalEngine; init => Core = Core with { GoalEngine = value }; }

    /// <summary>多目标注册表 — 管理多个 GoalEngine 实例</summary>
    public IGoalRegistry? GoalRegistry { get => Core.GoalRegistry; init => Core = Core with { GoalRegistry = value }; }

    /// <summary>Cron 任务存储</summary>
    public ICronTaskStore? CronTaskStore { get => Core.CronTaskStore; init => Core = Core with { CronTaskStore = value }; }

    /// <summary>精简模式服务</summary>
    public ISimpleModeService? SimpleModeService { get => Core.SimpleModeService; init => Core = Core with { SimpleModeService = value }; }

    /// <summary>简报模式服务</summary>
    public IBriefModeService? BriefModeService { get => Core.BriefModeService; init => Core = Core with { BriefModeService = value }; }

    /// <summary>Hook 配置管理器</summary>
    public IHookConfigurationManager? HookConfigurationManager { get => Core.HookConfigurationManager; init => Core = Core with { HookConfigurationManager = value }; }

    /// <summary>状态栏数据</summary>
    public StatusBarData? StatusBarData { get; init; }

    /// <summary>插件管理器</summary>
    public IPluginManager? PluginManager { get => Core.PluginManager; init => Core = Core with { PluginManager = value }; }

    /// <summary>Bridge 客户端</summary>
    public BridgeClient? BridgeClient { get => Core.BridgeClient; init => Core = Core with { BridgeClient = value }; }

    /// <summary>工作流配置 — 运行时可替换引用（/vendor、/fast 等命令通过 with 表达式构造新 config 后写回）</summary>
    public WorkflowConfig? WorkflowConfig { get => Core.WorkflowConfig; set => Core = Core with { WorkflowConfig = value }; }

    /// <summary>执行设置提供者</summary>
    public IExecutionSettingsProvider? ExecutionSettingsProvider { get => Core.ExecutionSettingsProvider; init => Core = Core with { ExecutionSettingsProvider = value }; }

    /// <summary>记忆管理服务</summary>
    public IMemoryManagementService? MemoryManagementService { get => Core.MemoryManagementService; init => Core = Core with { MemoryManagementService = value }; }

    /// <summary>任务服务</summary>
    public ITaskService? TaskService { get => Core.TaskService; init => Core = Core with { TaskService = value }; }

    /// <summary>待办服务</summary>
    public ITodoService? TodoService { get => Core.TodoService; init => Core = Core with { TodoService = value }; }

    /// <summary>使用量追踪器</summary>
    public IUsageTracker? UsageTracker { get => Core.UsageTracker; init => Core = Core with { UsageTracker = value }; }

    /// <summary>权限管理器</summary>
    public IAgentPermissionManager? PermissionManager { get => Core.PermissionManager; init => Core = Core with { PermissionManager = value }; }

    /// <summary>思考存储</summary>
    public IThinkingStore? ThinkingStore { get => Core.ThinkingStore; init => Core = Core with { ThinkingStore = value }; }

    /// <summary>速率限制追踪器</summary>
    public IRateLimitTracker? RateLimitTracker { get => Core.RateLimitTracker; init => Core = Core with { RateLimitTracker = value }; }

    /// <summary>工作流执行器</summary>
    public IWorkflowTaskExecutor? WorkflowTaskExecutor { get => Core.WorkflowTaskExecutor; init => Core = Core with { WorkflowTaskExecutor = value }; }

    /// <summary>剪贴板服务</summary>
    public IClipboardService? ClipboardService { get => Core.ClipboardService; init => Core = Core with { ClipboardService = value }; }

    /// <summary>工作区服务</summary>
    public IWorkspaceService? WorkspaceService { get => Core.WorkspaceService; init => Core = Core with { WorkspaceService = value }; }

    /// <summary>文件操作追踪器</summary>
    public IFileOperationTracker? FileOperationTracker { get => Core.FileOperationTracker; init => Core = Core with { FileOperationTracker = value }; }

    /// <summary>Turn Diff 提供者</summary>
    public ITurnDiffProvider? TurnDiffProvider { get; init; }

    /// <summary>会话标签服务</summary>
    public ISessionTagService? SessionTagService { get => Core.SessionTagService; init => Core = Core with { SessionTagService = value }; }

    /// <summary>Web 服务</summary>
    public IWebService? WebService { get; init; }

    /// <summary>事件消费者 — 用于触发 system/status 等 SDK 事件（可选，CLI 路径注入）</summary>
    public IEventConsumer? EventConsumer { get; init; }

    /// <summary>文件系统抽象</summary>
    public required IFileSystem FileSystem { get; init; }
}