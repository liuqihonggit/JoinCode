namespace JoinCode.Gui.Hosting;

/// <summary>工具摘要 — 名称与描述，供 GUI #工具补全展示</summary>
public sealed record ToolSummary(string Name, string Description);

/// <summary>子代理摘要 — 名称、描述与显示标识，供 GUI @子代理补全展示</summary>
public sealed record SubAgentSummary(string Name, string Description, string DisplayId);

/// <summary>技能摘要 — 名称、描述与可调用标记，供 GUI 技能面板/斜杠补全展示</summary>
public sealed record SkillSummary(string Name, string Description, bool ModelInvocable, string? Path);

/// <summary>
/// JCC 引擎宿主门面 — UI 与引擎解耦的唯一边界。
/// ViewModel 只允许依赖此接口与 Abstractions 门面类型，禁止直接触碰引擎内部实现。
/// </summary>
public interface IJccChatSession : IAsyncDisposable {
    /// <summary>引擎会话是否就绪（可发送消息）</summary>
    bool IsReady { get; }

    /// <summary>
    /// 引擎的会话存储统一入口 — 供 GUI GuiSessionStore 切换到 .json + 子目录格式,
    /// 与 CLI --continue 共享同一会话文件。引擎未组装时返回 null(GUI 用旧 .json 兜底)。
    /// </summary>
    ITranscriptService? TranscriptService { get; }

    /// <summary>
    /// 引擎后台通知队列 — 供宿主在用户交互挂起时探测后台完成事件并主动 Defer。
    /// 占位会话/测试桩默认 null（不启用后台唤醒）。
    /// </summary>
    IAgentNotificationQueue? NotificationQueue => null;

    /// <summary>
    /// 引擎的唤醒目标注册表（ADR 0171）— 宿主按会话登记 IAgentWakeTarget，
    /// 后台完成事件在会话空闲时才能开出 wakeup turn。占位会话/测试桩默认 null（不启用唤醒）。
    /// </summary>
    IAgentWakeTargetRegistry? WakeTargets => null;

    /// <summary>后台待确认票据队列 — 宿主待确认收件箱读取与结算的数据源；占位会话默认 null。</summary>
    IPendingConfirmationQueue? PendingConfirmationQueue => null;

    /// <summary>待确认票据前台结算器 — 批准/拒绝并回传通知给发起代理；占位会话默认 null。</summary>
    IPendingConfirmationResolver? PendingConfirmationResolver => null;

    /// <summary>初始化引擎会话（加载配置 + 组装 DI + 解析 IChatService）</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>以事件流方式发送消息（含工具调用迭代），是聊天界面主通道</summary>
    IAsyncEnumerable<ChatStreamEvent> StreamAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>
    /// 轮内注入（steer）— 把用户输入投递给**当前轮的下一个 step**（不排队、不开新轮）。
    /// 对齐 DSH <c>agent.steer(input)</c>：引擎在该步开头把文本落成用户消息，并在流里回
    /// <see cref="ChatStreamEventType.SteerInput"/> 事件。默认实现返回 false（引擎未装配注入通道）。
    /// </summary>
    /// <param name="sessionId">目标会话（须与正在运行的轮次同一会话）</param>
    /// <param name="text">用户输入文本</param>
    /// <returns>投递成功返回 true；引擎未装配注入邮箱返回 false</returns>
    bool TrySteerInput(string sessionId, string text) => false;

    /// <summary>
    /// 执行斜杠命令（G1 对齐 TUI）：解析 → CmdMap 路由（斜杠命令→MCP 工具）→ 捕获输出。
    /// 返回命令输出文本；未知命令返回带提示的错误文案。非 / 前缀输入行为未定义。
    /// </summary>
    Task<string> ExecuteSlashCommandAsync(string input, CancellationToken cancellationToken = default);

    /// <summary>
    /// 斜杠命令确认回调（T9）— /exit、/commit 等需要确认的命令经此获取用户决策。
    /// UI 注入后弹确认框；为 null 时默认拒绝（等价取消）。
    /// </summary>
    Func<string, bool>? SlashConfirmHandler { get; set; }

    /// <summary>
    /// 退出请求事件（T9）— /exit 确认通过后触发，UI 层订阅并关闭窗口。
    /// </summary>
    event Action? ExitRequested;

    /// <summary>
    /// 权限确认回调 — 引擎权限确认点（<c>IPermissionConfirmationHandler.ConfirmAsync</c>）经此询问 UI。
    /// UI 注入后返回决策；为 null 时引擎默认拒绝（等价于 Deny）。
    /// 决策为 Allow/AlwaysAllow 时引擎自行临时批准工具并在同轮继续执行，无需重发消息。
    /// </summary>
    Func<PermissionConfirmationRequest, Task<PermissionConfirmationDecision>>? PermissionConfirmationHandler { get; set; }

    /// <summary>
    /// AskUserQuestion 弹窗回调 — 引擎调用 AskUserQuestion MCP 工具时，
    /// 通过此回调在 UI 线程弹出对话框获取用户选择。为 null 时回退到自动选择第一项。
    /// </summary>
    Func<QuestionItem, Task<AskUserQuestionResult>>? AskUserQuestionDialogCallback { get; set; }

    /// <summary>
    /// 批量提问回调 — 一次交回全部问题（DSH 问题卡片单卡多问）。
    /// UI 注入后优先于 <see cref="AskUserQuestionDialogCallback"/>；为 null 时回退逐题弹窗。
    /// </summary>
    Func<List<QuestionItem>, CancellationToken, Task<AskUserQuestionResult>>? AskUserQuestionsCallback {
        get => null;
        set { }
    }

    /// <summary>获取当前会话消息列表</summary>
    Task<IReadOnlyList<ApiMessageRecord>> GetMessagesAsync(CancellationToken cancellationToken = default);

    /// <summary>清空会话历史</summary>
    Task ClearHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>撤回最近一轮对话</summary>
    Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default);

    /// <summary>当前启用供应商名称（如 deepseek/openai/sensenova，驱动模型下拉分组成员）</summary>
    string CurrentVendor { get; }

    /// <summary>当前启用的模型 ID</summary>
    string CurrentModelId { get; }

    /// <summary>配置文件驱动的供应商→模型列表映射（改 settings.json vendor 自动驱动下拉）</summary>
    IReadOnlyDictionary<string, IReadOnlyList<string>> VendorModelMap { get; }

    /// <summary>刷新 VendorModelMap（热重载入口，由 GUI 配置变更监控调用）</summary>
    void RefreshVendorModelMap();

    /// <summary>切换会话 — 引擎按 sessionId 隔离对话历史，切回时自动恢复</summary>
    void SwitchSession(string sessionId);

    /// <summary>
    /// 从持久化历史灌入底层对话上下文 — GUI 新进程时 <c>StateService</c> 内存为空，
    /// <see cref="SwitchSession"/> 仅切换 sessionId 不加载历史。此方法把磁盘恢复的
    /// 历史消息逐条灌入 <c>IChatContextManager</c>，使后续 <see cref="StreamAsync"/>
    /// 发送时 LLM 能收到完整历史。对齐 CLI /resume 的 <c>LoadContextAsync</c> 语义。
    /// </summary>
    /// <param name="messages">按时间顺序的历史消息（Role + Content），不含当前轮新消息</param>
    Task LoadHistoryAsync(IReadOnlyList<EngineHistoryMessage> messages, CancellationToken cancellationToken = default);

    /// <summary>切换当前模型（回写共享 WorkflowConfig.Provider.ModelId，下次请求引擎即生效）</summary>
    Task SetModelAsync(string modelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 切换当前供应商并持久化到 settings.json（对齐 CLI ProviderCommand 语义，
    /// 键 "provider" 与 SettingsJson 生成器 jsonName 一致），保证 GUI 重启后保留所选供应商。
    /// 切换后引擎按新供应商的 DefaultModelId 重置 ModelId 并持久化，避免旧模型不属于新供应商。
    /// </summary>
    Task SetVendorAsync(string vendor, CancellationToken cancellationToken = default);

    /// <summary>
    /// 更新供应商密钥的运行时副本 — 模型页保存/移除密钥后调用，下一次请求即用新密钥。
    /// 只更新与当前供应商匹配的凭据；其他供应商的密钥由下次切换供应商时从 auth.json 读取。
    /// 默认实现为空（占位会话/测试脚本会话无需处理）。
    /// </summary>
    /// <param name="provider">供应商路由（auth.json 键）</param>
    /// <param name="value">明文密钥；null 表示移除</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task SetCredentialAsync(string provider, string? value, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// 当前推理力度（默认 Auto；对齐 CLI /effort current 语义）。
    /// 进程内引擎经 <c>IExecutionSettingsProvider.EffortLevel</c> 实时消费。
    /// </summary>
    EffortLevel EffortLevel { get; }

    /// <summary>
    /// 设置推理力度并持久化到 settings.json（对齐 CLI /effort：
    /// auto → 移除持久化键，其它级别 → 写 effortLevel 键）。
    /// </summary>
    Task SetEffortLevelAsync(EffortLevel effortLevel, CancellationToken cancellationToken = default);

    /// <summary>
    /// 应用系统提示词 — 经 <c>IChatService.SetSystemPromptAsync</c>（admin 管道）替换静态系统提示词，
    /// 对齐 CLI SystemPromptApplyStep 的 --system-prompt 语义。下次请求即生效。
    /// </summary>
    Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default);

    /// <summary>
    /// 当前温度 — 未设置返回 null，引擎回退 LlmParameters.Chat（默认 0.7）。
    /// </summary>
    float? Temperature { get; }

    /// <summary>
    /// 当前最大长度 — 未设置返回 null，引擎回退 LlmParameters.Chat（默认 2000）。
    /// </summary>
    int? MaxTokens { get; }

    /// <summary>
    /// 设置温度并即时生效 — 经共享 ExecutionSettingsProvider 覆盖引擎默认值。
    /// </summary>
    Task SetTemperatureAsync(float temperature, CancellationToken cancellationToken = default);

    /// <summary>
    /// 设置最大长度并即时生效 — 经共享 ExecutionSettingsProvider 覆盖引擎默认值。
    /// </summary>
    Task SetMaxTokensAsync(int maxTokens, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取可用斜杠命令清单 — 由源码生成器从 [ChatCommand] 特性自动提取，
    /// 供 GUI 命令面板消费。不包含隐藏命令。
    /// </summary>
    IReadOnlyList<SlashCommandMetadata> GetAvailableSlashCommands();

    /// <summary>
    /// 获取可用工具清单 — 从引擎 IToolRegistry 提取工具名与描述，
    /// 供 GUI #工具补全消费。引擎未注册时返回空列表。
    /// </summary>
    Task<IReadOnlyList<ToolSummary>> GetAvailableToolsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 更新工具黑名单 — 运行时动态拦截 AI 工具调用（MCP 工具）。
    /// 传入空集合清除所有拦截；传入工具名集合则拦截对应工具（AI 调用时被 ToolHealthScoringMiddleware 拒绝）。
    /// 委托到引擎 IToolHealthMonitor.UpdateBlacklist（双变量原子切换，立即生效）。
    /// 占位会话无真实引擎，空实现。
    /// </summary>
    /// <param name="blacklistedTools">要拦截的工具名集合（支持精确匹配，如 git_commit/git_push/bash）</param>
    void UpdateToolBlacklist(HashSet<string> blacklistedTools);

    /// <summary>
    /// 更新受保护盘号集合 — 运行时动态拦截涉及保护盘根目录的扫盘/删盘命令（ADR 0123）。
    /// 传入空集合清除所有盘保护；传入盘号集合（如 {"C:", "D:"}）则拦截涉及这些盘根目录的命令。
    /// 委托到引擎 IProtectedDriveStore.Update（volatile 双变量原子切换，立即生效）。
    /// 占位会话无真实引擎，空实现。
    /// </summary>
    /// <param name="protectedDrives">受保护盘号集合（如 {"C:", "D:"}，盘号格式为大写字母+冒号）</param>
    void UpdateProtectedDrives(HashSet<string> protectedDrives);

    /// <summary>
    /// 直接执行引擎工具（绕过 AI/聊天流）— 供 GUI 按钮直接调用引擎能力（任务5）。
    /// 委托到引擎 IToolRegistry.ExecuteToolAsync。工具不存在时返回 IsError=true 的错误结果。
    /// 占位会话返回错误提示"引擎未就绪"。
    /// </summary>
    /// <param name="toolName">工具名（如 "bash"、"file_read"、"git_status"）</param>
    /// <param name="arguments">工具参数（JSON 元素字典，schema 用 GetToolInfoAsync 查询）</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<ToolResult> ExecuteToolAsync(string toolName, Dictionary<string, JsonElement> arguments, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取工具参数 schema — 供 GUI 构造参数表单（任务5）。
    /// 委托到引擎 IToolRegistry.GetToolInfoAsync。占位会话返回 null。
    /// </summary>
    /// <param name="toolName">工具名</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<ToolInfo?> GetToolInfoAsync(string toolName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 设置权限模式 — 运行时切换权限检查行为（Plan/Auto/Ask/Bypass/Unattended）。
    /// 委托到引擎 IToolPermissionManager.SetPermissionModeAsync。
    /// GUI 无人值守开关切换时调用，使权限模式实际生效（修复 ADR 0012 GUI 开关断裂缺口）。
    /// </summary>
    Task SetPermissionModeAsync(PermissionMode mode, CancellationToken cancellationToken = default);

    /// <summary>
    /// 当前权限模式 — 读引擎 IToolPermissionManager.GetCurrentModeAsync（安全闸后的实际生效值）。
    /// 未注册权限系统时返回 <see cref="PermissionMode.Auto"/>（DSH 权限预设目录默认值，TASK058 B1）。
    /// </summary>
    Task<PermissionMode> GetCurrentPermissionModeAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(PermissionMode.Auto);

    /// <summary>
    /// 获取可用子代理清单 — 从 IAgentDefinitionProvider 提取全部代理定义
    /// （内置 + 插件 + 用户.md + 项目.md），供 GUI @子代理补全消费。引擎未注册时返回空列表。
    /// </summary>
    Task<IReadOnlyList<SubAgentSummary>> GetAvailableSubAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SubAgentSummary>>([]);

    /// <summary>
    /// 获取可用技能清单 — 从引擎 ISkillService 提取，供 GUI 技能面板与 / 补全消费。
    /// 引擎未注册技能服务时返回空列表（占位会话默认空实现）。
    /// </summary>
    Task<IReadOnlyList<SkillSummary>> GetAvailableSkillsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SkillSummary>>([]);

    /// <summary>
    /// 当前主题 — 从全局配置读取（键 ConfigKeys.Theme，存储源由 SettingSourceMap 决定），
    /// 对齐 CLI /theme。未设置或损坏返回 <see cref="ThemeKind.Auto"/>（对齐 CLI GetCurrentThemeAsync 默认回退）。
    /// </summary>
    Task<ThemeKind> GetThemeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 设置主题并持久化到全局配置（键 ConfigKeys.Theme，存储源由 SettingSourceMap 决定），
    /// 对齐 CLI ThemeCommand，保证 GUI 重启后保留，且 CLI /theme 与 GUI 主题双向联动。
    /// </summary>
    Task SetThemeAsync(ThemeKind theme, CancellationToken cancellationToken = default);

    /// <summary>
    /// settings.json theme 变更事件 — 外部（如 CLI /theme）改 theme 时驱动 GUI 热重载，
    /// 实现主题双向绑定。参数为解析后的 <see cref="ThemeKind"/>。
    /// </summary>
    event EventHandler<ThemeKind>? ThemeChanged;

    /// <summary>
    /// 检测到系统睡眠/挂起（ADR 0177 需求⑤）— 参数是被剔除的时间缺口。
    /// <para>
    /// 宿主订阅后必须**主动告诉用户**：用户睡醒看到"任务已运行 3 小时"会以为要超时了，
    /// 而活跃预算其实只走了几分钟。这条事件就是让界面把"AI 已感知"说出来的唯一入口。
    /// </para>
    /// <para>占位会话/测试桩默认永不触发。</para>
    /// </summary>
    event Action<TimeSpan>? SuspendedDetected {
        add { }
        remove { }
    }

    /// <summary>
    /// 会话关闭前的逐会话收尾（ADR 0172）— 停监控 + 终止本会话仍在跑的工具子进程。
    /// 默认空实现：占位/测试桩没有工具进程可收尾。
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    Task StopSessionBackgroundWorkAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// 获取后台子代理快照 — 权威数据源（IAgentService 运行列表 + 活跃 fork 归并），
    /// 驱动 GUI 后台代理管理面板。默认空实现：占位/测试桩无需关心。
    /// </summary>
    Task<IReadOnlyList<BackgroundAgentInfo>> GetBackgroundAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<BackgroundAgentInfo>>([]);

    /// <summary>终止后台代理（先按 agentId 停止，未命中再按 forkId 取消）。默认不支持（返回 false）</summary>
    Task<bool> StopBackgroundAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// 获取本会话仍在跑/已结束的后台工具任务快照 — 托管工具调用（Pending）的运行面板数据源。
    /// 默认空实现：占位/测试桩没有工具任务宿主。
    /// </summary>
    Task<IReadOnlyList<BackgroundToolTaskInfo>> GetBackgroundToolTasksAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<BackgroundToolTaskInfo>>([]);

    /// <summary>取消一个后台工具任务（tool_task_cancel 的面板入口）。默认不支持（返回 false）</summary>
    Task<bool> StopBackgroundToolTaskAsync(string taskId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// 获取本会话仍在跑的 shell 后台进程（ADR 0177 需求⑥）— 与托管工具任务是两类东西：
    /// 前者是真实子进程，后者是引擎调度的托管单元，面板必须都能看到、都能停。
    /// 默认空实现：占位/测试桩没有工具生命周期表。
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    Task<IReadOnlyList<BackgroundShellTaskInfo>> GetBackgroundShellTasksAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<BackgroundShellTaskInfo>>([]);

    /// <summary>
    /// 掐死一个 shell 后台进程（面板停止按钮）— 与列表同口径按会话校验，默认不支持（返回 false）。
    /// </summary>
    /// <param name="taskId">面板行句柄（实例键）</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<bool> StopBackgroundShellTaskAsync(string taskId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>中断子代理当前 work（非终止）— teammate 进 idle 等 next prompt，可恢复。默认不支持（返回 false）</summary>
    Task<bool> InterruptSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// 把"用户在前台关闭了后台任务"回灌给主代理（ADR 0172 §2）— 空闲直接开轮，运行中进注入邮箱。
    /// 默认空实现：占位/测试桩没有唤醒通道，无需关心。
    /// </summary>
    /// <param name="sessionId">会话 ID（唤醒按会话寻址）</param>
    /// <param name="kind">任务类别（subagent / fork / teammate / shell / tool）</param>
    /// <param name="taskId">任务标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task NotifyBackgroundTaskCancelledAsync(string sessionId, string kind, string taskId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>按名称查找运行中子代理 ID（@提及路由）。默认不支持（返回 null）</summary>
    Task<string?> FindSubAgentIdByNameAsync(string name, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    /// <summary>把用户输入直接转发给指定子代理（绕过主代理 LLM）。默认不支持（返回 false）</summary>
    Task<bool> ForwardInputToSubAgentAsync(string agentId, string message, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>获取子代理的 worktree 隔离目录（未启用返回 null）。默认不支持</summary>
    Task<string?> GetSubAgentWorktreePathAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    /// <summary>获取主会话的子会话列表（fork 子代理，需求11 树形展示）。默认不支持（返回空）</summary>
    Task<IReadOnlyList<SubSessionInfo>> GetSubSessionsAsync(string parentSessionId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SubSessionInfo>>([]);

    /// <summary>
    /// 暂停指定子代理 — 委托 InterruptSubAgentAsync（teammate 进 idle 等 next prompt，可恢复）。
    /// 子代理视图 + MCP subagent_control(pause) 调用。默认不支持（返回 false）。
    /// </summary>
    Task<bool> PauseSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// 恢复指定子代理 — 委托 ForwardInputToSubAgentAsync（转发空消息唤醒 idle teammate）。
    /// 子代理视图 + MCP subagent_control(resume) 调用。默认不支持（返回 false）。
    /// </summary>
    Task<bool> ResumeSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// 暂停所有运行中子代理 — 遍历 GetBackgroundAgentsAsync 对 running 状态逐个暂停。
    /// TopBar"暂停所有子代理"按钮 + MCP subagent_control(pause_all) 调用。默认不支持（返回 0）。
    /// </summary>
    Task<int> PauseAllSubAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(0);

    /// <summary>
    /// 恢复所有暂停中子代理 — 遍历 GetBackgroundAgentsAsync 对 paused 状态逐个恢复。
    /// TopBar"恢复所有子代理"按钮 + MCP subagent_control(resume_all) 调用。默认不支持（返回 0）。
    /// </summary>
    Task<int> ResumeAllSubAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(0);

    /// <summary>
    /// 终止指定子代理 — 委托 IAgentService.StopAgentAsync（终止性，不可恢复）。
    /// 子代理视图按钮 + MCP subagent_control(stop) 调用。默认不支持（返回 false）。
    /// </summary>
    Task<bool> StopSubAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// 终止所有运行中子代理 — 遍历 GetBackgroundAgentsAsync 对 running/paused 状态逐个终止。
    /// TopBar"终止所有子代理"按钮 + MCP subagent_control(stop_all) 调用。默认不支持（返回 0）。
    /// </summary>
    Task<int> StopAllSubAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(0);

    /// <summary>
    /// 获取 Goal 进度快照 — 供 GUI 显示节点级进度（已完成/总数/当前节点名）。
    /// TopBar goal 按钮进度显示。默认不支持（返回 null）。
    /// </summary>
    Task<GoalProgress?> GetGoalProgressAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<GoalProgress?>(null);

    /// <summary>
    /// 重置运行时计数器 — 双击 ESC 时调用，重置工具配额/循环检测等运行时状态（不清空聊天历史）。
    /// 默认实现仅重置静态 ToolQuotaService；JccChatSession 覆盖以额外重置 IOutputLoopDetector。
    /// </summary>
    Task ResetCountersAsync(CancellationToken cancellationToken = default) {
        ToolQuotaService.Reset();
        return Task.CompletedTask;
    }
}

/// <summary>子会话信息 — 供 GUI 树形展示（需求11）</summary>
public sealed record SubSessionInfo(string Id, string ParentSessionId, string Title, string State, string? WorktreePath);

/// <summary>
/// 灌入引擎的对话历史条目 — 角色与正文成对出现，替代 <c>(MessageRole, string)</c> 元组。
/// </summary>
/// <param name="Role">消息角色。</param>
/// <param name="Content">消息正文。</param>
public sealed record EngineHistoryMessage(MessageRole Role, string Content);