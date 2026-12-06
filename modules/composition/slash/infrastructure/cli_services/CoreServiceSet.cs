namespace JoinCode.ChatCommands;

/// <summary>
/// 核心服务集合 — <see cref="CommandServices"/> 与 EngineServiceContext 共享的 23 个可选服务属性。
/// <para>
/// 两类此前各自平铺同一批服务引用；集中到本 record 后服务装配单一来源，
/// 新增/替换服务只改这里，命令层与引擎会话层同时受益。
/// </para>
/// </summary>
public sealed record CoreServiceSet {
    /// <summary>DI 服务提供者。</summary>
    public IServiceProvider? ServiceProvider { get; init; }

    /// <summary>目标引擎 — 负责目标分解与执行调度。</summary>
    public IGoalEngine? GoalEngine { get; init; }

    /// <summary>目标注册表 — 管理已注册的目标定义。</summary>
    public IGoalRegistry? GoalRegistry { get; init; }

    /// <summary>定时任务存储 — 持久化 cron 定时任务。</summary>
    public ICronTaskStore? CronTaskStore { get; init; }

    /// <summary>桥接客户端 — 与外部进程通信的桥接层。</summary>
    public BridgeClient? BridgeClient { get; init; }

    /// <summary>工作流配置 — 工作流执行参数与策略。</summary>
    public WorkflowConfig? WorkflowConfig { get; init; }

    /// <summary>简单模式服务 — 简化交互模式下的会话处理。</summary>
    public ISimpleModeService? SimpleModeService { get; init; }

    /// <summary>简洁模式服务 — 精简输出模式下的会话处理。</summary>
    public IBriefModeService? BriefModeService { get; init; }

    /// <summary>钩子配置管理器 — 管理生命周期钩子的配置与调度。</summary>
    public IHookConfigurationManager? HookConfigurationManager { get; init; }

    /// <summary>插件管理器 — 加载、卸载与调度插件。</summary>
    public IPluginManager? PluginManager { get; init; }

    /// <summary>执行设置提供者 — 提供当前执行环境的运行时设置。</summary>
    public IExecutionSettingsProvider? ExecutionSettingsProvider { get; init; }

    /// <summary>内存管理服务 — 上下文压缩与记忆回收。</summary>
    public IMemoryManagementService? MemoryManagementService { get; init; }

    /// <summary>任务服务 — 任务生命周期管理。</summary>
    public ITaskService? TaskService { get; init; }

    /// <summary>待办服务 — Todo 列表管理。</summary>
    public ITodoService? TodoService { get; init; }

    /// <summary>用量追踪器 — Token 与调用用量统计。</summary>
    public IUsageTracker? UsageTracker { get; init; }

    /// <summary>权限管理器 — Agent 权限授予与校验。</summary>
    public IAgentPermissionManager? PermissionManager { get; init; }

    /// <summary>思考存储 — 模型思考内容持久化。</summary>
    public IThinkingStore? ThinkingStore { get; init; }

    /// <summary>速率限制追踪器 — 请求速率与配额跟踪。</summary>
    public IRateLimitTracker? RateLimitTracker { get; init; }

    /// <summary>工作流任务执行器 — 工作流节点执行。</summary>
    public IWorkflowTaskExecutor? WorkflowTaskExecutor { get; init; }

    /// <summary>剪贴板服务 — 文本/图片剪贴板访问。</summary>
    public IClipboardService? ClipboardService { get; init; }

    /// <summary>工作区服务 — 工作区目录与文件操作。</summary>
    public IWorkspaceService? WorkspaceService { get; init; }

    /// <summary>文件操作追踪器 — 文件变更追踪。</summary>
    public IFileOperationTracker? FileOperationTracker { get; init; }

    /// <summary>会话标签服务 — 会话标签管理。</summary>
    public ISessionTagService? SessionTagService { get; init; }
}