namespace NativeTui.Host;

/// <summary>
/// 引擎会话组装 — BridgeServeCommand 的进程内直连版（ADR 0143 阶段二组装胶水）：
/// EngineSessionFactory.CreateGuiSessionAsync 建引擎会话 → 解析 PermissionChecker（等模式/安全闸初始化）与
/// IFastModeService → EngineTurnClient 构造（回合执行器延迟绑定 SessionController — 首次 submit 时绑定，
/// consumer 即事件出口；权限应用器绑定 PermissionChecker 安全闸）→ 种子 session_info 握手事件（banner 真实数据源）。
/// 引擎 Host 生命周期由本类持有（IAsyncDisposable — await using 保证异步 Dispose 避免线程池死锁）。
/// </summary>
public sealed class EngineSession : IAsyncDisposable {
    private readonly EngineSessionFactory.Result _engine;
    private readonly EngineTurnClient _client;
    private readonly TuiPermissionBridge _permissionBridge;
    private readonly TuiAskBridge _askBridge;
    private readonly PermissionChecker? _checker;
    private readonly IFastModeService? _fastMode;
    private readonly TuiCommandCallbacks _commandCallbacks;
    private readonly BackgroundTaskEventPump? _backgroundPump;
    private readonly bool _isHubSession;
    private volatile bool _loggedIn;
    private volatile string? _credentialHint;
    private volatile string? _credentialShortHint;


    private EngineSession(EngineSessionFactory.Result engine, EngineTurnClient client, TuiPermissionBridge permissionBridge, TuiAskBridge askBridge, PermissionChecker? checker, IFastModeService? fastMode, TuiCommandCallbacks commandCallbacks, BackgroundTaskEventPump? backgroundPump, bool loggedIn, string? credentialHint, string? credentialShortHint) {
        _engine = engine;
        _client = client;
        _permissionBridge = permissionBridge;
        _askBridge = askBridge;
        _checker = checker;
        _fastMode = fastMode;
        _commandCallbacks = commandCallbacks;
        _backgroundPump = backgroundPump;
        _isHubSession = IsHubConfig(engine.Config);
        _loggedIn = loggedIn;
        _credentialHint = credentialHint;
        _credentialShortHint = credentialShortHint;
    }

    /// <summary>回合客户端 — 主循环消费面（Submit/Interrupt/SetPermissionMode/DrainEvents）。</summary>
    public EngineTurnClient Client => _client;

    /// <summary>权限确认桥 — Program 在 shell 构造后 Bind（引擎 PendingConfirmation → TUI 对话框闭环，M7-3）。</summary>
    public TuiPermissionBridge PermissionBridge => _permissionBridge;

    /// <summary>问答桥 — Program 在 shell 构造后 Bind + 安装通知探测（ask 挂起期间后台回调 → 对话框 Deferred 关闭，TASK103 S14）。</summary>
    public TuiAskBridge AskBridge => _askBridge;

    /// <summary>命令交互回调桥 — Program 在 shell 构造后 Bind（/clear 清滚动区、/exit 结束主循环 → ReplShell 能力，M8-5）。</summary>
    public TuiCommandCallbacks CommandCallbacks => _commandCallbacks;

    /// <summary>引擎服务容器 — 宿主组装层消费（命令清单/历史种子等只读解析）。</summary>
    public IServiceProvider Services => _engine.Services;

    /// <summary>当前会话标识 — 历史种子排除当前会话防双份。
    /// ADR 0167 — 必须实时读 <see cref="IChatContextManager.SessionId"/>：`/clear` 换代后工厂生成的
    /// init 快照（`_engine.SessionId`）已过期，新查询的 SessionController 会拿旧 id 写旧 transcript。</summary>
    public SessionId SessionId =>
        _engine.Services.GetService<IChatContextManager>()?.SessionId ?? _engine.SessionId;

    /// <summary>重发 session_info 事件 — 模型/供应商切换等运行时状态变化后刷新 banner（ReplBridgeDriver.ApplySessionInfo 差分上屏）。
    /// Hub 模式的登录态来自 <see cref="_loggedIn"/>（/config/default 探测 + 登录后刷新），不能用本地空 ApiKey 判定（TASK188）。</summary>
    /// <summary>立即推送一轮后台任务与蜂群快照（internal — 真机自检用；与回合结束边界同一出口）。</summary>
    internal Task PublishBackgroundSnapshotAsync() =>
        _backgroundPump?.PublishSnapshotAsync(CancellationToken.None) ?? Task.CompletedTask;

    public void RefreshSessionInfo() => _client.Enqueue(BuildSessionInfoEvent(
        _checker, _fastMode, _engine.Config, _isHubSession ? _loggedIn : null,
        _isHubSession ? _credentialHint : null, _isHubSession ? _credentialShortHint : null));

    /// <summary>是否 Hub 会话（凭据与模型都在 Hub 侧，本地 Provider.ApiKey 恒为空）。</summary>
    public bool IsHubSession => _isHubSession;

    /// <summary>首跑未登录 — 宿主据此输出一次 /login 引导（footer 的「未登录」是状态栏，不是步骤说明）。</summary>
    public bool NeedsFirstRunHint => _isHubSession && !_loggedIn;

    /// <summary>Hub 下发的未登录原因（如环境变量 Key 被拒）— 首跑引导优先用它，避免一律说 /login。</summary>
    public string? CredentialHint => _isHubSession ? _credentialHint : null;

    /// <summary>Hub 下发的短状态栏文案 — 非空时不重复输出首启长提示（footer 已可见）。</summary>
    public string? CredentialShortHint => _isHubSession ? _credentialShortHint : null;

    /// <summary>启动时 Hub 已登录但目录还没模型（Hub 启动拉取慢/网络抖动）— 宿主后台补拉，避免"必须重启"。</summary>
    public bool ShouldRefreshModelsAtStartup =>
        _isHubSession && _loggedIn && string.IsNullOrWhiteSpace(_engine.Config?.Provider?.ModelId);

    /// <summary>
    /// 登录后刷新（TASK188）— 重拉 Hub 凭据态与模型目录 → 自动选模型 → 重发 session_info。
    /// 登录写 auth.yml 后 Hub 侧是异步热重载，所以按 <paramref name="waitForModels"/> 轮询一段时间：
    /// 否则刷新发生在 Hub 拉模型之前，横幅仍是"当前模型未设置"，用户以为登录没生效。
    /// </summary>
    /// <param name="waitForModels">true = 最多等 ~10s 直到目录有模型（登录路径）；false = 单次探测（启动补拉之外的场景）。</param>
    /// <param name="announce">true = 刷新结果以系统旁白上屏（登录路径）；false = 静默（启动补拉）。</param>
    public async Task RefreshHubSessionAsync(bool waitForModels = false, bool announce = false, CancellationToken cancellationToken = default) {
        try {
            if (!_isHubSession) {
                RefreshSessionInfo();
                return;
            }

            HubModelInfo? selected = null;
            var deadlineMs = Environment.TickCount64 + (waitForModels ? 10_000 : 2_500);
            while (true) {
                var (loggedIn, credentialHint, credentialShortHint, models) = await HubSessionProbe.FetchAsync(cancellationToken).ConfigureAwait(false);
                // 凭据态一旦变化立刻刷新 session_info（否则等模型目录轮询 10s 期间，登录成功与状态栏“未登录”同屏矛盾）。
                var credentialsChanged = false;
                if (loggedIn is { } state && state != _loggedIn) {
                    _loggedIn = state;
                    credentialsChanged = true;
                }
                if (!string.Equals(_credentialHint, credentialHint, StringComparison.Ordinal)) {
                    _credentialHint = credentialHint;
                    credentialsChanged = true;
                }
                if (!string.Equals(_credentialShortHint, credentialShortHint, StringComparison.Ordinal)) {
                    _credentialShortHint = credentialShortHint;
                    credentialsChanged = true;
                }
                if (credentialsChanged) RefreshSessionInfo();
                if (models is { Count: > 0 }) {
                    selected = await ApplyHubModelsAsync(models, cancellationToken).ConfigureAwait(false);
                    break;
                }
                if (Environment.TickCount64 >= deadlineMs) break;
                await Task.Delay(FeatureFlagCatalog.GetTimeSpan("EngineSession.DelayMs"), cancellationToken).ConfigureAwait(false);
            }

            RefreshSessionInfo();
            if (!announce) return;

            _client.Enqueue(new BridgeEvent.SystemNotice(selected is not null
                ? $"登录成功：{selected.Provider} / {selected.Name} —— 直接输入问题开始"
                : _loggedIn
                    ? "已检测到凭据，但 Hub 还没拉到模型 —— 检查网络与 Key 后重新 /login，或稍候用 /model 选择"
                    : "登录未完成 —— 输入 /login 重新选择供应商"));
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            Diag.WriteLine($"[HUB] 登录后刷新失败: {ex.Message}");
            RefreshSessionInfo();
        }
    }

    /// <summary>应用 Hub 模型目录 — 选模型（保留当前选择，否则首个可用）并写入 DI 模型配置 + 主模型 + settings。</summary>
    private async Task<HubModelInfo?> ApplyHubModelsAsync(List<HubModelInfo> models, CancellationToken cancellationToken) {
        if (_engine.Config?.Provider is not { } provider) return null;

        var currentModel = string.IsNullOrWhiteSpace(_fastMode?.PrimaryModelId) ? provider.ModelId : _fastMode.PrimaryModelId;
        var vendorFilter = string.Equals(provider.Vendor, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)
            ? null
            : provider.Vendor;
        var selected = EngineApplicationBuilder.SelectHubModel(models, currentModel, vendorFilter);

        if (_engine.Services.GetService<IModelConfigLoader>() is { } loader)
            EngineApplicationBuilder.ApplyHubModelsToConfigLoader(loader, models, selected);

        // Provider 是 DI 单例里的可变对象（VendorPickerAssembly 同款原地写）— 每轮请求读的就是它
        provider.Vendor = selected.Provider;
        provider.ModelId = selected.Name;
        _fastMode?.SetPrimaryModel(selected.Name);
        if (_engine.Services.GetService<IConfigurationService>() is { } configuration)
            await configuration.SetAsync("model", selected.Name, cancellationToken).ConfigureAwait(false);
        return selected;
    }

    /// <summary>Hub 协议会话判定 — LoadHubConfigAsync 固定写 Protocol=hub 且 ApiKey 为空。</summary>
    private static bool IsHubConfig(WorkflowConfig? config) =>
        string.Equals(config?.Provider?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);

    /// <summary>TUI 静默日志 provider（internal — 测试断言非 Console：Console 直写 stderr 与 inline 渲染交错致光标错乱/横向线残影）。
    /// 错误反馈走 EngineTurnClient Error 事件链（● 回合执行失败），不依赖引擎日志。</summary>
    internal static ILoggerProvider LoggerProvider => SilentLoggerProvider.Instance;

    /// <summary>组装引擎会话 — 建会话（TuiInteractionModule 注册权限确认 handler；静默 logger —
    /// Console 日志直写 stderr 会与 inline 渲染交错破坏光标追踪，错误反馈走 EngineTurnClient Error 事件链）
    /// → 解析权限/模型 → 构造回合客户端 → 种子 session_info；失败时释放已建引擎 Host。</summary>
    public static async Task<EngineSession> CreateAsync(CancellationToken cancellationToken = default) {
        var permissionBridge = new TuiPermissionBridge();
        var askBridge = new TuiAskBridge();
        var engine = await EngineSessionFactory.CreateGuiSessionAsync(
            extraModules: [new TuiInteractionModule(permissionBridge, askBridge)],
            loggerProvider: LoggerProvider,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        try {
            var checker = await ResolvePermissionCheckerAsync(engine.Services).ConfigureAwait(false);
            var fastMode = engine.Services.GetService<IFastModeService>();
            askBridge.AttachNotificationQueue(engine.Services.GetService<IAgentNotificationQueue>());
            var sessionObjectId = new Session().ObjectId;
            var commandCallbacks = CreateCommandCallbacks(permissionBridge);
            var backgroundPump = CreateBackgroundPump(engine.Services, engine);
            if (engine.ChatService is null) throw new InvalidOperationException("TUI 模式需要聊天服务，但 ChatService 为 null");
            var chatService = engine.ChatService;
            var sessionStartHookState = engine.Services.GetService<JoinCode.Abstractions.Interfaces.ISessionStartHookState>()
                ?? new JoinCode.Adapters.SessionStartHookState();
            var client = CreateTurnClient(engine, chatService, checker, backgroundPump, commandCallbacks, sessionStartHookState, sessionObjectId);
            if (backgroundPump is not null) {
                backgroundPump.Bind(client.Consumer);
                await backgroundPump.StartAsync().ConfigureAwait(false);
            }
            var toolMap = engine.Services.GetService<Services.SystemActuator.SessionToolMap>();
            if (toolMap is not null && backgroundPump is not null) {
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：TUI 宿主生命周期与进程一致，事件源随会话销毁
                toolMap.Clock.SuspendedDetected += gap => backgroundPump.PublishSystemNotice(
                    BackgroundEventTexts.SuspendedNotice(gap));
#pragma warning restore JCC9313

            }
            var login = await ResolveLoginStatusAsync(engine, cancellationToken).ConfigureAwait(false);
            var session = new EngineSession(
                engine, client, permissionBridge, askBridge, checker, fastMode, commandCallbacks, backgroundPump,
                login.LoggedIn, login.CredentialHint, login.CredentialShortHint);
            client.Enqueue(BuildSessionInfoEvent(checker, fastMode, engine.Config, login.LoggedIn, login.CredentialHint, login.CredentialShortHint));
            return session;
        } catch {
            await engine.Host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class LoginStatus {
        internal bool LoggedIn;
        internal string? CredentialHint;
        internal string? CredentialShortHint;
    }

    private static TuiCommandCallbacks CreateCommandCallbacks(TuiPermissionBridge permissionBridge) {
        var commandCallbacks = new TuiCommandCallbacks();
        commandCallbacks.BindInteractions(
            confirm: message => MapConfirmResult(permissionBridge.Confirm(CommandConfirmToolName, message).Action),
            prompt: null,
            readPassword: null,
            beginSessionPicker: null);
        return commandCallbacks;
    }

    private static BackgroundTaskEventPump? CreateBackgroundPump(IServiceProvider services, EngineSessionFactory.Result engine) {
        var forkManager = services.GetService<IForkSubAgentManager>();
        var teammateExecutor = services.GetService<IInProcessTeammateTaskExecutor>();
        var shellRegistry = services.GetService<ISystemActuatorRegistry>();
        var toolTaskHost = services.GetService<IToolTaskHost>();
        var swarmService = services.GetService<ISwarmService>();
        if (forkManager is null && teammateExecutor is null && shellRegistry is null && toolTaskHost is null && swarmService is null) return null;
        // 会话在 /clear 后换代（ADR 0167）：泵按实时会话寻址，不用启动快照里的会话 ID
        return new BackgroundTaskEventPump(
            forkManager,
            teammateExecutor,
            waker: services.GetService<IAgentWaker>(),
            mailbox: services.GetService<ISteerInputMailbox>(),
            sessionId: engine.SessionId,
            shellRegistry: shellRegistry,
            toolTaskHost: toolTaskHost,
            swarmService: swarmService,
            sessionProvider: () => services.GetService<IChatContextManager>()?.SessionId ?? engine.SessionId);
    }

    private static async Task StartNewConversationAsync(EngineSessionFactory.Result engine, IChatService chatService) {
        var contextManager = engine.Services.GetService<IChatContextManager>();
        if (contextManager is null) {
            await chatService.ClearHistoryAsync(CancellationToken.None).ConfigureAwait(false);
            return;
        }
        CancelOldSessionBackgroundTasks(engine.Services, contextManager.SessionId);
        await global::Core.Context.SessionEpochSwitcher.BeginNewAsync(
            contextManager,
            engine.Services.GetService<ITranscriptService>(),
            new global::Core.Context.SessionEpochOptions {
                ProjectPath = Environment.CurrentDirectory,
                ReleaseOldBucket = false,
            },
            logger: engine.Services.GetService<ILogger<EngineSession>>(),
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>会话翻页前取消旧会话在跑后台任务并清看门狗状态（ADR 0227）。</summary>
    private static void CancelOldSessionBackgroundTasks(IServiceProvider services, SessionId? sessionId) {
        if (sessionId is not { } sid || sid.IsEmpty)
            return;
        var cancelled = services.GetService<IToolTaskHost>()?.CancelSession(sid) ?? 0;
        services.GetService<IToolTaskWatchdogMonitor>()?.ClearSession(sid);
        Diag.WriteLine($"[WATCHDOG] session end cancelled tasks session={sid} count={cancelled}");
    }

    private static EngineTurnClient CreateTurnClient(EngineSessionFactory.Result engine, IChatService chatService, PermissionChecker? checker, BackgroundTaskEventPump? backgroundPump, TuiCommandCallbacks commandCallbacks, JoinCode.Abstractions.Interfaces.ISessionStartHookState sessionStartHookState, ObjectId sessionObjectId) {
        var wakeRegistry = engine.Services.GetService<IAgentWakeTargetRegistry>();
        EngineTurnClient? turnClientRef = null;
        TuiAgentWakeTarget? wakeTarget = null;
        void EnsureWakeTarget() {
            if (wakeRegistry is null || turnClientRef is null) return;
            var wakeSessionId = engine.Services.GetService<IChatContextManager>()?.SessionId ?? engine.SessionId;
            if (wakeSessionId.IsEmpty) return;
            wakeTarget ??= new TuiAgentWakeTarget(turnClientRef);
            wakeRegistry.Register(wakeSessionId, wakeTarget);
        }
        var client = new EngineTurnClient(
            (input, consumer, turnCt) => {
                EnsureWakeTarget();
                if (JoinCode.ChatCommands.SlashCommandInput.IsCommandInput(input)) {
                    return DispatchSlashCommandAsync(engine.Services, input, consumer, commandCallbacks, turnCt);
                }
                var controller = new SessionController(
                    chatService, consumer, new TurnDiffService(),
                    engine.Services.GetService<IChatContextManager>()?.SessionId ?? engine.SessionId,
                    engine.Services,
                    mainAgent: EngineAgentFactory.CreateMainAgent(engine.Services, sessionObjectId),
                    sessionStartHookState: sessionStartHookState);
                return RunTurnAsync(controller, input, turnCt);
            },
            BuildPermissionModeApplier(checker),
            backgroundPump,
            () => StartNewConversationAsync(engine, chatService),
            steerMailbox: engine.Services.GetService<ISteerInputMailbox>(),
            sessionProvider: () => engine.Services.GetService<IChatContextManager>()?.SessionId ?? engine.SessionId);
        turnClientRef = client;
        EnsureWakeTarget();
        return client;
    }

    private static async Task<LoginStatus> ResolveLoginStatusAsync(EngineSessionFactory.Result engine, CancellationToken cancellationToken) {
        if (!IsHubConfig(engine.Config)) {
            return new LoginStatus { LoggedIn = !string.IsNullOrWhiteSpace(engine.Config?.Provider?.ApiKey) };
        }
        var credential = await HubSessionProbe.TryGetCredentialAsync(cancellationToken).ConfigureAwait(false);
        return new LoginStatus {
            LoggedIn = credential.LoggedIn ?? true,
            CredentialHint = credential.CredentialHint,
            CredentialShortHint = credential.CredentialShortHint
        };
    }

    /// <summary>解析引擎权限检查器（等模式/安全闸初始化完成；未注册返回 null — 降级为仅展示默认值）。</summary>
    private static async Task<PermissionChecker?> ResolvePermissionCheckerAsync(IServiceProvider services) {
        if (services.GetService<SecurityPermissionChecker>() is not PermissionChecker checker)
            return null;

        await checker.ModeInitialization.ConfigureAwait(false);
        return checker;
    }

    /// <summary>组装会话握手事件（internal — 测试断言 SetPrimaryModel 后 Model 字段更新）。版本（引擎程序集）/当前模型（FastMode 主模型，未设置为 null）/
    /// 权限模式（安全闸后的实际值）/bypass 可用性（!DisableBypassGate）/cwd/供应商（WorkflowConfig.Provider.Vendor，TASK058 banner 显示）/
    /// 登录态（TASK188 — Hub 模式由 /config/default 探测传入；直连模式仍以本地 ApiKey 非空判定）/ 未登录原因（Hub credentialHint）。</summary>
    internal static BridgeEvent.SessionInfo BuildSessionInfoEvent(
        PermissionChecker? checker, IFastModeService? fastMode, WorkflowConfig? config = null,
        bool? loggedIn = null, string? loginHint = null, string? loginShortHint = null) {
        var version = typeof(EngineSessionFactory).Assembly.GetName().Version is { } v ? v.ToString(3) : "0.0.0";
        var mode = checker?.CurrentMode ?? EnginePermissionMode.Auto;
        var vendor = config?.Provider?.Vendor;
        // "hub" 是内部协议名，不是用户选的供应商 — 横幅显示 hub/xxx 只会让人困惑（TASK188）
        if (string.Equals(vendor, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase))
            vendor = null;
        var logged = loggedIn ?? !string.IsNullOrWhiteSpace(config?.Provider?.ApiKey);
        return new BridgeEvent.SessionInfo(
            Version: version,
            Model: string.IsNullOrWhiteSpace(fastMode?.PrimaryModelId) ? null : fastMode.PrimaryModelId,
            PermissionMode: EnginePermissionModeExtensions.ToValue(mode),
            BypassAvailable: checker?.DisableBypassGate is not true,
            Cwd: Environment.CurrentDirectory,
            Vendor: string.IsNullOrWhiteSpace(vendor) ? null : vendor,
            LoggedIn: logged,
            LoginHint: loginHint,
            LoginShortHint: loginShortHint);
    }

    /// <summary>构造权限模式应用器 — 解析字符串（FromValue）→ 应用（CurrentMode setter 含 bypass 安全闸）→
    /// 读回实际生效值转字符串（被闸拦截时与请求值不同）；未知值/无权限系统返回 null（client 发 Error 诱导）。</summary>
    private static EngineTurnClient.PermissionModeApplier? BuildPermissionModeApplier(PermissionChecker? checker) {
        if (checker is null)
            return null;

        return mode => {
            if (EnginePermissionModeExtensions.FromValue(mode) is not { } parsed)
                return null;

            checker.CurrentMode = parsed;
            return EnginePermissionModeExtensions.ToValue(checker.CurrentMode);
        };
    }

    /// <summary>执行单个回合 — SessionTurnResult 翻译为 EngineTurnClient 异常语义。
    /// 权限确认已改 ConfirmAsync 异步等待（ADR 0142）：Host 无 UI 时处理器自动 Deny，
    /// 工具拒绝走回合失败 → Error 事件（消息含 Esc 打断诱导），无抛异常重试路径。</summary>
    private static async Task RunTurnAsync(SessionController controller, string input, CancellationToken ct) {
        var result = await controller.StreamResponseAsync(input, ct).ConfigureAwait(false);
        var ex = TranslateTurnResult(result);
        if (ex is not null)
            throw ex;
    }

    /// <summary>斜杠命令回合（TASK064 — 引擎 SlashCommandRunner 共享链路：解析→路由→执行→输出捕获）：
    /// 输出经 AnsiStripper 剥离 SGR 色码（命令侧彩色输出与 TUI Cell/StyleId 渲染模型不兼容 —
    /// ESC 零宽跳过后残骸显示为 "38;2;153;153;153m──" 形态）再经 consumer.OnText/OnDone 上屏
    ///（AssistantMessage 纯文本渲染）；未知命令同样上屏诱导（/help 提示）— 不落 LLM
    ///（对齐"命令不触发 AI"：注册命令走命令执行，未知命令报错，两者都不消耗模型调用）。
    /// M8-5 交互回调接线：clearScreen/onExitRequested 经 TuiCommandCallbacks 透传（/clear 清 TUI 滚动区、
    /// /exit 结束主循环；Bind 前为 null — 命令侧 ?.Invoke 安全降级对齐 Runner 可空语义）；
    /// S8/TASK065 F2 交互面透传：confirm 组装期闭环走权限对话框 TCS 桥（selftest 等非交互宿主
    /// 也有 confirm 能力）；交互模式 Program 在 shell 构造后 BindInteractions 重绑 confirm/prompt
    /// 为 ReplShell 命令对话框同步桥（语义更准；解锁 /commit /login /resume 等交互命令）；
    /// readPassword 密文模态（TASK065 F2b — 回显 PasswordMask 等宽遮蔽、Enter 提交原文/Esc 取消 null，
    /// 数据层原文仅存协调器，渲染层不落明文）。
    /// TASK065 F6 — 命令回合标记 consumer 纯文本模式（OnDone 跳过 Markdig 投影，防 /help 类
    /// 缩进对齐文本被解释为代码块/表格错位；对话回合 Markdown 不受影响）。
    /// internal static — 回调透传链测试面（fake DI 驱动真实命令注册链）。
    /// TASK065 F1 融合 — onExitRequested 包装带命令名（Runner 回调无参 → 解析 input 补 reason 上提示行）。</summary>
    internal static async Task DispatchSlashCommandAsync(
        IServiceProvider services, string input, IEventConsumer consumer, TuiCommandCallbacks commandCallbacks, CancellationToken ct) {
        if (consumer is InProcessEventConsumer inProcess) {
            inProcess.BeginCommandTurn();
        }

        var result = await SlashCommandRunner.RunAsync(
            input, services,
            clearScreen: commandCallbacks.ClearScreen,
            confirm: commandCallbacks.Confirm,
            prompt: commandCallbacks.Prompt,
            readPassword: commandCallbacks.ReadPassword,
            beginSessionPicker: commandCallbacks.BeginSessionPicker,
            onExitRequested: commandCallbacks.OnExitRequested,
            eventConsumer: consumer,
            cancellationToken: ct).ConfigureAwait(false);

        var output = AnsiStripper.Strip(result.Output).TrimEnd();
        // TASK073 Phase 4: trigger local command output event (NDJSON stream-json mode outputs system/local_command_output)
        consumer.OnLocalCommandOutput(output);
        if (output.Length > 0) {
            consumer.OnText(output);
        }

        // TASK070 C6/DSG046 — 命令数据载荷投影结构化事件（/compact 成功 → compact_completed，
        // TUI 据此 Reset 用量警告 + 通知上屏；其余命令无载荷零影响）。
        // 顺序在 OnDone 之前 — 压缩事件先于回合终态到达，Driver 侧 Reset 不跨回合。
        if (result.Data is CompactSummaryData summary) {
            consumer.OnCompactCompleted(summary.MessagesSummarized, summary.OriginalTokens, summary.CompressedTokens, isAuto: false);
        }

        consumer.OnDone(usage: null, modelId: null);
    }

    /// <summary>命令确认对话框工具名（S8 — TuiPermissionBridge 挂起权限对话框的工具行显示名，中文文案规范）。</summary>
    private const string CommandConfirmToolName = "确认";

    /// <summary>确认结果映射 — Allow/AlwaysAllow → true（确认），Deny → false（拒绝）。
    /// internal static — confirm 闭环映射的纯函数测试面（S8）。</summary>
    internal static bool MapConfirmResult(PermissionConfirmAction action) => action != PermissionConfirmAction.Deny;

    /// <summary>翻译轮次结果 — 成功=null（client 发 turn_completed）；取消=OperationCanceledException（turn_interrupted）；
    /// 超时/错误=InvalidOperationException（client 发 Error 事件，消息含 Host 交互诱导 — Esc 打断 + 网络检查）。</summary>
    internal static Exception? TranslateTurnResult(SessionTurnResult result) {
        if (result.Succeeded)
            return null;
        if (result.WasCancelled)
            return new OperationCanceledException();
        if (result.TimedOut)
            return new InvalidOperationException(
                $"API 请求超时（{result.TimeoutMs}ms 无响应）。可按 Esc 打断后重试，或检查网络连接与 API 服务状态。");
        return new InvalidOperationException(result.ErrorMessage ?? "回合执行失败（未知错误）");
    }

    /// <summary>释放 — 后台任务泵退订（先于引擎 Host — Actor 释放后事件源消失）+ 取消在途回合（client.Dispose 快速返回）+ 异步释放引擎 Host。</summary>
    public async ValueTask DisposeAsync() {

        if (_backgroundPump is not null) {
            await _backgroundPump.DisposeAsync().ConfigureAwait(false);
        }

        _client.Dispose();
        await _engine.Host.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// TUI 命令交互回调桥（M8-5 + S8 交互面）— SlashCommandRunner 交互回调的延迟绑定容器：
/// EngineSession.CreateAsync 组装期创建并随回合执行器闭包传递（Bind 前回调为 null —
/// 命令侧 ?.Invoke 安全降级，对齐 Runner 可空语义：清屏跳过/退出信号丢弃/确认默认拒绝/输入 null）；
/// Program 在 shell 构造后 Bind：/clear → ReplShell 清滚动区、/exit → ReplShell 主循环结束。
/// S8 交互面（BindInteractions）：confirm 组装期闭环（TuiPermissionBridge TCS 桥两档映射）；
/// TASK065 F2 融合 — 交互模式 BindInteractions 重绑 confirm/prompt 为 ReplShell 命令对话框
/// 同步桥（语义更准：命令确认非工具权限；重绑幂等，独立于 Bind 的 shell 能力面互不覆盖）。
/// 对齐 TuiPermissionBridge.Bind 延迟绑定形态（shell 构造晚于引擎会话，引擎回合线程并发读 — volatile）。
/// </summary>
public sealed class TuiCommandCallbacks {
    private volatile Action? _clearScreen;
    private volatile Action? _onExitRequested;
    private volatile Func<string, bool>? _confirm;
    private volatile Func<string, string?>? _prompt;
    private volatile Func<string, string?>? _readPassword;
    private volatile Func<SessionPickerRequest, CancellationToken, Task<string?>>? _beginSessionPicker;

    /// <summary>绑定 TUI 能力（Program 交互模式组装点 — shell 构造后、Run 前调用；重绑幂等覆盖。
    /// 只覆盖 shell 能力面（clearScreen/onExitRequested），不触碰 BindInteractions 交互面）。</summary>
    public void Bind(Action? clearScreen, Action? onExitRequested) {
        _clearScreen = clearScreen;
        _onExitRequested = onExitRequested;
    }

    /// <summary>绑定命令交互回调（S8 — confirm/prompt/readPassword/beginSessionPicker；独立于 Bind 的 shell 能力面，
    /// 重绑幂等覆盖。null = 该回调降级 — 命令侧默认拒绝/空输入/回退 CLI Selector）。</summary>
    public void BindInteractions(Func<string, bool>? confirm, Func<string, string?>? prompt, Func<string, string?>? readPassword, Func<SessionPickerRequest, CancellationToken, Task<string?>>? beginSessionPicker) {
        _confirm = confirm;
        _prompt = prompt;
        _readPassword = readPassword;
        _beginSessionPicker = beginSessionPicker;
    }

    /// <summary>清屏回调（/clear → 清 TUI 滚动区，保留 banner+spinner 常驻项；Bind 前为 null — 命令侧跳过）。</summary>
    public Action? ClearScreen => _clearScreen;

    /// <summary>退出请求回调（/exit ShouldContinue=false → 结束 TUI 主循环；Bind 前为 null — 信号降级丢弃）。</summary>
    public Action? OnExitRequested => _onExitRequested;

    /// <summary>确认回调（交互模式经 BindInteractions 重绑为 ReplShell 命令确认对话框同步桥 —
    /// TASK065 F2，/commit /exit 等；组装期初值为权限对话框两档映射。null — 命令侧默认拒绝）。</summary>
    public Func<string, bool>? Confirm => _confirm;

    /// <summary>自由输入回调（交互模式经 BindInteractions 重绑为 ReplShell 命令输入对话框同步桥 —
    /// TASK065 F2，/login /resume 等。null — 命令侧默认空输入）。</summary>
    public Func<string, string?>? Prompt => _prompt;

    /// <summary>密码输入回调（交互模式经 BindInteractions 重绑为 ReplShell 命令密文输入对话框同步桥 —
    /// TASK065 F2b，回显 PasswordMask 遮蔽 + Enter 提交原文/Esc null。null — 命令侧默认空串降级）。</summary>
    public Func<string, string?>? ReadPassword => _readPassword;

    /// <summary>TUI 会话选择器回调（交互模式经 BindInteractions 重绑为 ReplShell SessionPickerDialog —
    /// /session /resume 等命令选择历史会话。null — 命令侧回退 CLI 简化版 Selector）。</summary>
    public Func<SessionPickerRequest, CancellationToken, Task<string?>>? BeginSessionPicker => _beginSessionPicker;

    /// <summary>已绑定任一回调（internal — Program 接线测试断言面）。</summary>
    internal bool IsBound => _clearScreen is not null || _onExitRequested is not null
        || _confirm is not null || _prompt is not null || _readPassword is not null
        || _beginSessionPicker is not null;
}
