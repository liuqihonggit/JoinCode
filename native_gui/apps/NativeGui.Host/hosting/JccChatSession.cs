namespace JoinCode.Gui.Hosting;


/// <summary>
/// 引擎会话实现 — 进程内组装真实 AI 工作流（AddAiWorkflowServices + 共享管道），
/// 替代骨架阶段的占位回显。UI 与引擎解耦的唯一边界仍为 <c>IJccChatSession</c>。
/// 引擎具体组装收敛在本类，不蔓延到 Views/ViewModels。
/// </summary>
internal sealed partial class JccChatSession : IJccChatSession {
    private readonly IServiceProvider _services;
    private readonly IChatService _chat;
    private readonly JoinCode.Abstractions.Configuration.WorkflowConfig _config;
    private readonly IExecutionSettingsProvider? _executionSettings;
    private readonly IModelConfigLoader _modelConfigLoader;
    private readonly Func<ValueTask>? _disposeAsync;

    /// <summary>引擎侧权限确认器 — 宿主注入的委托在此转发（引擎确认点由 GuiPermissionConfirmationHandler 转接）</summary>
    private readonly GuiPermissionConfirmationHandler? _enginePermissionHandler;

    private Func<PermissionConfirmationRequest, Task<PermissionConfirmationDecision>>? _permissionConfirmationHandler;

    /// <inheritdoc />
    public Func<PermissionConfirmationRequest, Task<PermissionConfirmationDecision>>? PermissionConfirmationHandler {
        get => _permissionConfirmationHandler;
        set {
            _permissionConfirmationHandler = value;
            if (_enginePermissionHandler is not null)
                _enginePermissionHandler.Handler = value;
        }
    }

    /// <summary>
    /// AskUserQuestion 弹窗回调 — 由 MainWindow 在初始化时设置。
    /// AvaloniaInteractiveService 通过此回调在 UI 线程弹出对话框。
    /// </summary>
    public Func<QuestionItem, Task<AskUserQuestionResult>>? AskUserQuestionDialogCallback {
        get => _interactiveService?.ShowDialogCallback;
        set { if (_interactiveService is not null) _interactiveService.ShowDialogCallback = value; }
    }

    /// <summary>
    /// 批量提问回调 — DSH Web UI 一次卡片承载全部问题；设置后 AvaloniaInteractiveService
    /// 优先走批量回调，不再逐题弹原生对话框。
    /// </summary>
    public Func<List<QuestionItem>, CancellationToken, Task<AskUserQuestionResult>>? AskUserQuestionsCallback {
        get => _interactiveService?.ShowQuestionsCallback;
        set { if (_interactiveService is not null) _interactiveService.ShowQuestionsCallback = value; }
    }

    private readonly AvaloniaInteractiveService? _interactiveService;

    internal JccChatSession(
        IServiceProvider services,
        IChatService chat,
        JoinCode.Abstractions.Configuration.WorkflowConfig config,
        IExecutionSettingsProvider? executionSettings = null,
        IModelConfigLoader? modelConfigLoader = null,
        Func<ValueTask>? disposeAsync = null) {
        _services = services;
        _chat = chat;
        _config = config;
        _executionSettings = executionSettings;
        _modelConfigLoader = modelConfigLoader ?? services.GetService<IModelConfigLoader>() ?? new ModelConfigLoader();
        _disposeAsync = disposeAsync;

        _interactiveService = services.GetService<IInteractiveService>() as AvaloniaInteractiveService;
        _enginePermissionHandler = services.GetService<IPermissionConfirmationHandler>() as GuiPermissionConfirmationHandler;

        // 订阅 settings.json 变更 — theme 键变更时触发 ThemeChanged 驱动 GUI 热重载（双向绑定）
        var configService = services.GetService<IConfigurationService>();
        if (configService is not null) {
            _settingChangedSubscription = JoinCode.Abstractions.Interfaces.ConfigurationServiceSubscriptions
                .SubscribeSettingChanged(configService, OnSettingChanged);
        }

        // ADR 0177 需求⑤：引擎的活跃时钟在睡眠恢复时会报缺口，宿主据此主动告知用户"AI 已感知"。
        // 时钟是进程级单例，订阅一次即可；DisposeAsync 里必须释放 token（ADR 0219：订阅 token 生命周期必须覆盖事件源寿命）。
        var toolMap = services.GetService<Services.SystemActuator.SessionToolMap>();
        if (toolMap is not null) {
            _toolClock = toolMap.Clock;
            _suspendedSubscription = JoinCode.Abstractions.Clock.ClockSubscriptions
                .SubscribeSuspendedDetected(_toolClock, OnSuspended);
        }

        VendorModelMap = BuildVendorModelMap();
    }

    /// <inheritdoc />
    public event Action<TimeSpan>? SuspendedDetected;

    /// <summary>订阅的活跃时钟 — DisposeAsync 时退订，避免进程级时钟一直握住本会话</summary>
    private JoinCode.Abstractions.Clock.IActiveRuntimeClock? _toolClock;
    private IDisposable? _settingChangedSubscription;
    private IDisposable? _suspendedSubscription;

    /// <summary>活跃时钟报告睡眠缺口 — 原样转发（订阅方负责呈现，本类不猜 UI）</summary>
    /// <param name="gap">被剔除的时间缺口</param>
    private void OnSuspended(TimeSpan gap) => SuspendedDetected?.Invoke(gap);

    /// <inheritdoc />
    public event EventHandler<ThemeKind>? ThemeChanged;



    /// <summary>
    /// 创建引擎会话：调用引擎侧 EngineSessionFactory 一行完成 LoadConfig+BuildHost+ConfigureModules，
    /// 消除 GUI 和 CLI 的双引擎初始化差异。
    /// ADR 0143 Step 4：gui 切直引 engine 后不再传 cli 的 CliRegistrationModule——
    /// HOST 25 类型全是终端交互/pipe/CLI 启动步骤形态，Avalonia GUI 有自己的交互栈。
    /// </summary>
    public static async Task<IJccChatSession> CreateAsync(
        CancellationToken cancellationToken = default) {
        var swTotal = System.Diagnostics.Stopwatch.StartNew();
        var result = await EngineSessionFactory.CreateGuiSessionAsync(
            [new GuiInteractionModule()], cancellationToken: cancellationToken);
        App.LogDiag($"[JccChatSession] EngineSessionFactory.CreateGuiSessionAsync: {swTotal.ElapsedMilliseconds}ms");

        var executionSettings = result.Services.GetService<IExecutionSettingsProvider>();

        Func<ValueTask> disposeAsync = result.Host is IAsyncDisposable ad
            ? () => ad.DisposeAsync()
            : () => { result.Host.Dispose(); return ValueTask.CompletedTask; };

        // EngineSessionFactory 的 ChatService 是可空的（SkipFlags.ChatServices 让无聊天场景省掉装配），
        // 而 GUI 会话的定义就是「有聊天面板」，缺了它后面的每次调用都会在更深处空引用。
        return new JccChatSession(
            result.Services,
            result.ChatService ?? throw new InvalidOperationException(
                "引擎会话未装配 IChatService：GUI 会话依赖它提供聊天能力，"
                + "检查 CreateGuiSessionAsync 的 SkipFlags.ChatServices 是否被误开启。"),
            result.Config,
            executionSettings,
            disposeAsync: disposeAsync);
    }

    /// <summary>会话是否就绪 — 引擎会话始终返回 true</summary>
    public bool IsReady => true;

    /// <inheritdoc />
    public ITranscriptService? TranscriptService => _services.GetService<ITranscriptService>();

    /// <inheritdoc />
    public IAgentNotificationQueue? NotificationQueue => _services.GetService<IAgentNotificationQueue>();

    /// <inheritdoc />
    public IAgentWakeTargetRegistry? WakeTargets => _services.GetService<IAgentWakeTargetRegistry>();

    /// <inheritdoc />
    public IPendingConfirmationQueue? PendingConfirmationQueue => _services.GetService<IPendingConfirmationQueue>();

    /// <inheritdoc />
    public IPendingConfirmationResolver? PendingConfirmationResolver => _services.GetService<IPendingConfirmationResolver>();

    /// <summary>流式发送用户消息 — 权限确认由引擎侧 <see cref="IPermissionConfirmationHandler.ConfirmAsync"/> 同轮处理，此处直通</summary>
    public IAsyncEnumerable<ChatStreamEvent> StreamAsync(
        string message,
        CancellationToken cancellationToken = default)
        => _chat.StreamWithEventsAsync(message, cancellationToken);

    /// <summary>
    /// 执行斜杠命令 — 委托共享 <see cref="SlashCommandRunner"/>（与 TUI 同一链路）。
    /// T9：确认回调经 SlashConfirmHandler 注入（GUI 弹窗），退出请求经 ExitRequested 事件上浮。
    /// </summary>
    public Func<string, bool>? SlashConfirmHandler { get; set; }

    /// <summary>退出请求事件 — 斜杠命令触发 /exit 时上浮到 UI 关闭窗口</summary>
    public event Action? ExitRequested;

    /// <summary>执行斜杠命令 — 委托共享 SlashCommandRunner，确认回调与退出请求经注入上浮</summary>
    public async Task<string> ExecuteSlashCommandAsync(string input, CancellationToken cancellationToken = default) {
        var result = await SlashCommandRunner.RunAsync(
            input,
            _services,
            confirm: message => SlashConfirmHandler?.Invoke(message) ?? false,
            onExitRequested: () => ExitRequested?.Invoke(),
            cancellationToken: cancellationToken);
        return result.Output;
    }

    /// <summary>获取底层对话消息记录 — 委托引擎 IChatService.GetMessageListAsync</summary>
    public Task<IReadOnlyList<ApiMessageRecord>> GetMessagesAsync(CancellationToken cancellationToken = default)
        => _chat.GetMessageListAsync(cancellationToken);

    /// <summary>
    /// 应用系统提示词 — 转发到引擎 IChatService.SetSystemPromptAsync（admin 管道替换静态提示词），
    /// 对齐 CLI SystemPromptApplyStep 的 --system-prompt 语义。
    /// </summary>
    public Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default)
        => _chat.SetSystemPromptAsync(systemPrompt, cancellationToken);

    /// <summary>
    /// 当前主题 — 从全局配置读取（键 ConfigKeys.Theme），对齐 CLI ThemeCommand。
    /// 未设置或损坏返回 <see cref="ThemeKind.Auto"/>（对齐 CLI GetCurrentThemeAsync 默认回退）。
    /// </summary>
    public async Task<ThemeKind> GetThemeAsync(CancellationToken cancellationToken = default) {
        var configService = _services.GetService<IConfigurationService>();
        if (configService is null)
            return ThemeKind.Auto;

        // 存储源由配置服务按 SettingSourceMap 决定（theme → ~/.jcc/global.json）
        var value = await configService.GetAsync(ConfigKeys.Theme, cancellationToken);
        return string.IsNullOrEmpty(value) ? ThemeKind.Auto : (ThemeKindExtensions.FromValue(value) ?? ThemeKind.Auto);
    }

    /// <summary>
    /// 设置主题并持久化到全局配置（键 ConfigKeys.Theme），对齐 CLI ThemeCommand。
    /// </summary>
    public async Task SetThemeAsync(ThemeKind theme, CancellationToken cancellationToken = default) {
        var configService = _services.GetService<IConfigurationService>();
        if (configService is not null)
            await configService.SetAsync(ConfigKeys.Theme, theme.ToValue(), cancellationToken);
    }

    /// <summary>清空当前会话历史 — 委托引擎 IChatService.ClearHistoryAsync</summary>
    public Task ClearHistoryAsync(CancellationToken cancellationToken = default)
        => _chat.ClearHistoryAsync(cancellationToken);

    /// <summary>回退上一轮对话 — 委托引擎 IChatService.RewindLastTurnAsync</summary>
    public Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default)
        => _chat.RewindLastTurnAsync(cancellationToken);

    /// <summary>
    /// 获取可用斜杠命令清单 — 从 DI 解析 <c>ISlashCommandCatalog</c>，未注册时兜底直接实例化
    /// <c>GeneratedSlashCommandCatalog</c>（对齐 TUI SlashCommandSource.Load 先例 — GUI 会话模块列表
    /// 不含 Composition slash 注册，靠源码生成目录兜底）。仍为空时返回空列表（降级）。
    /// </summary>
    public IReadOnlyList<SlashCommandMetadata> GetAvailableSlashCommands() {
        var catalog = _services.GetService<ISlashCommandCatalog>() ?? new GeneratedSlashCommandCatalog();
        return catalog.ByCategory.SelectMany(g => g.Value).Where(c => !c.IsHidden).ToList();
    }

    /// <summary>
    /// 获取可用工具清单 — 从 DI 解析 IToolRegistry，提取全部工具名与描述。
    /// 未注册时返回空列表（兜底）。
    /// </summary>
    public async Task<IReadOnlyList<ToolSummary>> GetAvailableToolsAsync(CancellationToken cancellationToken = default) {
        var registry = _services.GetService<IToolRegistry>();
        if (registry is null)
            return [];
        var tools = await registry.GetAllToolsAsync(cancellationToken);
        var list = new List<ToolSummary>(tools.Count);
        foreach (var handler in tools.Values)
            list.Add(new ToolSummary(handler.Name, handler.Description));
        return list;
    }

    /// <summary>
    /// 获取可用子代理清单 — 从 DI 解析 IAgentDefinitionProvider，提取全部代理定义的
    /// DisplayId 与 Description（Description 为空回退 WhenToUse）。未注册时返回空列表。
    /// </summary>
    public async Task<IReadOnlyList<SubAgentSummary>> GetAvailableSubAgentsAsync(CancellationToken cancellationToken = default) {
        var provider = _services.GetService<IAgentDefinitionProvider>();
        if (provider is null)
            return [];
        var definitions = await provider.GetAgentDefinitionsAsync(null, cancellationToken);
        var list = new List<SubAgentSummary>(definitions.Count);
        foreach (var def in definitions) {
            var displayId = def.DisplayId;
            var description = def.Description is { } d && !string.IsNullOrWhiteSpace(d) ? d : def.WhenToUse;
            list.Add(new SubAgentSummary(displayId, description, displayId));
        }
        return list;
    }

    /// <summary>
    /// 获取可用技能清单 — 从 DI 解析 ISkillService，映射名称/描述/模型可调用标记/源路径。
    /// 引擎未注册技能服务时返回空列表（DSH skills/list 仍可正常渲染空集）。
    /// </summary>
    public async Task<IReadOnlyList<SkillSummary>> GetAvailableSkillsAsync(CancellationToken cancellationToken = default) {
        if (_services.GetService<ISkillService>() is not { } skillService)
            return [];
        var skills = await skillService.GetAvailableSkillsAsync(cancellationToken);
        var list = new List<SkillSummary>(skills.Count);
        foreach (var skill in skills)
            list.Add(new SkillSummary(skill.Name, skill.Description, !skill.DisableModelInvocation, skill.SourcePath));
        return list;
    }

    /// <summary>
    /// 会话关闭前的逐会话收尾（ADR 0172）— 停监控 + 终止本会话仍在跑的工具子进程。
    /// <para>
    /// CLI 退出走托管服务 StopAsync 已经会 KillAll；但 GUI 关窗口/切会话时 Host 是
    /// DisposeAsync 而非 StopAsync，托管服务不会被停 —— 没有这一层，`dotnet build`
    /// 这类长命令会留在系统里，会话已经没了却没人看得见它、也没人能停它。
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">取消令牌（仅用于提前放弃，不影响已开始的清理）</param>
    public async Task StopSessionBackgroundWorkAsync(CancellationToken cancellationToken = default) {
        if (cancellationToken.IsCancellationRequested)
            return;

        // ADR 0173 P5b-B6：托管工具任务也按会话收尾 —— 只停子进程是不够的，
        // 工具调用已经被托管到后台时它不在 SessionToolMap 里，那一层杀不到它。
        CancelManagedToolTasks();

        if (_services.GetService<Services.SystemActuator.SessionToolMap>() is not { } toolMap)
            return;

        toolMap.StopMonitoring();
        var killed = toolMap.KillAll();
        if (killed > 0) {
            App.LogDiag($"[JccChatSession] 会话关闭，终止 {killed} 个仍在运行的工具子进程");
        }
    }

    /// <summary>终止本会话仍在跑的后台工具任务 — 报文按会话号寻址，不牵连其它会话。</summary>
    private void CancelManagedToolTasks() {
        var sessionId = _services.GetService<IChatContextManager>()?.SessionId;
        if (string.IsNullOrWhiteSpace(sessionId))
            return;
        if (_services.GetService<IToolTaskHost>() is not { } taskHost)
            return;

        var cancelled = taskHost.CancelSession(sessionId);
        if (cancelled > 0) {
            App.LogDiag($"[JccChatSession] 会话关闭，取消 {cancelled} 个后台工具任务");
        }
    }

    /// <summary>异步释放会话资源 — 先收尾本会话后台工具进程，再释放底层引擎 Host</summary>
    public async ValueTask DisposeAsync() {
        _settingChangedSubscription?.Dispose();
        _settingChangedSubscription = null;
        _suspendedSubscription?.Dispose();
        _suspendedSubscription = null;
        _toolClock = null;
        await StopSessionBackgroundWorkAsync();
        if (_disposeAsync is not null) {
            await _disposeAsync();
        }
    }

    /// <summary>暂停子代理 — 委托 InterruptSubAgentAsync（teammate 进 idle 等 next prompt）</summary>
    public Task<bool> PauseSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => InterruptSubAgentAsync(agentId, cancellationToken);

    /// <summary>恢复子代理 — 委托 ForwardInputToSubAgentAsync（转发空消息唤醒 idle teammate）</summary>
    public Task<bool> ResumeSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => ForwardInputToSubAgentAsync(agentId, string.Empty, cancellationToken);

    /// <summary>暂停所有运行中子代理 — 遍历后台代理对 running 状态逐个暂停</summary>
    public async Task<int> PauseAllSubAgentsAsync(CancellationToken cancellationToken = default) {
        var agents = await GetBackgroundAgentsAsync(cancellationToken);
        var running = agents.Where(a => a.State is AgentStatus.Running or AgentStatus.Pending);
        var count = 0;
        foreach (var agent in running) {
            if (await PauseSubAgentAsync(agent.AgentId, cancellationToken))
                count++;
        }
        return count;
    }

    /// <summary>恢复所有暂停中子代理 — 遍历后台代理对 paused 状态逐个恢复</summary>
    public async Task<int> ResumeAllSubAgentsAsync(CancellationToken cancellationToken = default) {
        var agents = await GetBackgroundAgentsAsync(cancellationToken);
        var paused = agents.Where(a => a.State is AgentStatus.Paused);
        var count = 0;
        foreach (var agent in paused) {
            if (await ResumeSubAgentAsync(agent.AgentId, cancellationToken))
                count++;
        }
        return count;
    }

    /// <summary>终止子代理 — 委托 StopBackgroundAgentAsync（终止性，不可恢复）</summary>
    public Task<bool> StopSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => StopBackgroundAgentAsync(agentId, cancellationToken);

    /// <summary>终止所有运行中子代理 — 遍历后台代理对 running/paused 状态逐个终止</summary>
    public async Task<int> StopAllSubAgentsAsync(CancellationToken cancellationToken = default) {
        var agents = await GetBackgroundAgentsAsync(cancellationToken);
        var active = agents.Where(a => a.State is AgentStatus.Running or AgentStatus.Paused or AgentStatus.Pending);
        var count = 0;
        foreach (var agent in active) {
            if (await StopSubAgentAsync(agent.AgentId, cancellationToken))
                count++;
        }
        return count;
    }

    /// <summary>获取 Goal 进度快照 — 委托 GoalEngine.TryGetGoalProgress</summary>
    public Task<GoalProgress?> GetGoalProgressAsync(CancellationToken cancellationToken = default) {
        var goalEngine = _services.GetService<Core.Goal.GoalEngine>();
        return Task.FromResult(goalEngine is not null && goalEngine.TryGetGoalProgress(out var progress) ? progress : null);
    }

    /// <summary>
    /// 重置运行时计数器 — 双击 ESC 时调用，重置工具配额 + 输出循环检测（不清空聊天历史）。
    /// </summary>
    public Task ResetCountersAsync(CancellationToken cancellationToken = default) {
        ToolQuotaService.Reset();
        _services.GetService<Core.Context.IOutputLoopDetector>()?.Reset();
        return Task.CompletedTask;
    }

}
