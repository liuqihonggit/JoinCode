namespace JoinCode.Cli;

/// <summary>
/// 纯 CLI 会话 — 使用纯控制台 I/O。
/// </summary>
public sealed class CliSession {
    private readonly CliSessionDependencies _deps;
    private readonly CliSessionRuntime _run;
    private readonly SessionController _controller;
    private readonly CliEventConsumer? _eventConsumer;
    private readonly CommandServices _commandServices;
    private readonly ICmdMap _cmdMap;

    /// <summary>
    /// 宿主级后台任务取消源 — 宿主退出时取消所有后台任务（防止孤儿 bash 子进程，ADR 0151 双向绑定）
    /// </summary>

    /// <summary>
    /// 会话实体 — 派生自 Entity，自动注册到 Session.Registry + ObjectIdManager
    /// </summary>

    /// <summary>
    /// 会话 ObjectId — 全局唯一标识，跨域引用用此
    /// </summary>

    /// <summary>
    /// 会话 ID 字符串 — 用于持久化隔离，可被 OverrideSessionId 覆盖以恢复原会话
    /// </summary>

    /// <summary>会话是否正在运行</summary>
    public bool IsRunning { get; private set; } = true;

    /// <summary>最后一次响应文本</summary>
    public string LastResponse { get; private set; } = string.Empty;

    /// <summary>本次会话的 LLM 调用轮次数（对齐 ClaudeCode SDK num_turns 语义）</summary>
    public int TotalTurns => _controller?.TotalTurns ?? 0;

    /// <summary>本回合 Done 权威 usage 快照（9对齐 ClaudeCode SDK usage 语义）</summary>
    public JoinCode.Abstractions.LLM.Chat.TokenUsage? LastUsage => _controller?.LastUsage;

    /// <summary>最近一回合的查询身份（TASK137）— NDJSON 结果消息按它归因。</summary>
    public QueryId? LastQueryId => _controller?.LastQueryId;

    /// <summary>本回合总成本美元（对齐 ClaudeCode SDK total_cost_usd 语义）</summary>
    public decimal LastCostUsd => _controller?.LastCostUsd ?? 0m;

    /// <summary>本回合 API 耗时毫秒（对齐 ClaudeCode SDK duration_api_ms 语义）</summary>
    public long LastApiDurationMs => _controller?.LastApiDurationMs ?? 0;

    /// <summary>本回合停止原因（对齐 ClaudeCode SDK stop_reason 语义）</summary>
    public string? LastStopReason => _controller?.LastStopReason;

    /// <summary>本回合结构化输出（对齐 ClaudeCode SDK structured_output 语义）</summary>
    public System.Text.Json.JsonElement? LastStructuredOutput => _controller?.LastStructuredOutput;

    /// <summary>权限拒绝列表（对齐 ClaudeCode SDK permission_denials 语义）</summary>
    public System.Collections.Generic.IReadOnlyList<Cli.Output.SdkPermissionDenial>? PermissionDenials => _eventConsumer?.PermissionDenials;

    /// <summary>聊天服务</summary>
    public IChatService ChatService => _controller.ChatService;

    /// <summary>DI 服务提供者</summary>
    public IServiceProvider? ServiceProvider => _deps.OptionalServices?.Core.ServiceProvider;

    /// <summary>构造 CLI 会话 — 初始化命令注册表、会话实体、主代理与命令服务上下文</summary>
    /// <param name="chatService">聊天服务</param>
    /// <param name="codeService">代码服务</param>
    /// <param name="planService">计划服务</param>
    /// <param name="toolRegistry">工具注册表</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="optionalServices">可选服务上下文；null 时使用默认空上下文</param>
    /// <param name="clock">时钟服务；null 时使用系统时钟</param>
    /// <param name="logger">日志记录器；null 时不记录日志</param>
    /// <param name="sessionId">会话 ID；null 时自动生成新会话 ID</param>
    /// <param name="agentMode">true 启用 AX 模式（NDJSON 事件流），false 为 DX 模式（彩色输出）— Bug 14: --format ndjson 接线</param>
    /// <param name="includePartialMessages">启用 --include-partial-messages（stream_event 透传，仅 NDJSON 模式生效）</param>
    public CliSession(
        IChatService chatService,
        ICodeService codeService,
        IPlanService planService,
        IToolRegistry toolRegistry,
        IFileSystem fs,
        EngineServiceContext? optionalServices = null,
        IClockService? clock = null,
        ILogger<CliSession>? logger = null,
        SessionId? sessionId = null,
        bool agentMode = false,
        bool includePartialMessages = false) {
        var resolvedClock = clock ?? SystemClockService.Instance;
        var resolvedCommandRegistry = optionalServices?.Core.ServiceProvider?.GetService<ChatCommandRegistry>()
            ?? new ChatCommandRegistry();
        if (optionalServices?.Core.ServiceProvider?.GetService<ChatCommandRegistry>() is null) {
            GeneratedCommandRegistration.RegisterAllChatCommands(resolvedCommandRegistry);
        }
        var sessionEntity = new Session();
        _deps = new CliSessionDependencies {
            CodeService = codeService,
            PlanService = planService,
            ToolRegistry = toolRegistry,
            Fs = fs,
            OptionalServices = optionalServices,
            CommandRegistry = resolvedCommandRegistry,
            TurnDiffService = new TurnDiffService(),
            Clock = resolvedClock,
            Logger = logger,
        };
        _run = new CliSessionRuntime {
            SessionStartedAt = resolvedClock.GetUtcNow(),
            SessionEntity = sessionEntity,
            SessionObjectId = sessionEntity.ObjectId,
            SessionId = sessionId ?? SessionId.From(SessionIdGenerator.Generate()),
        };
        _deps.OptionalServices?.Core.GoalEngine?.SetSessionId(_run.SessionId);
        _deps.OptionalServices?.Core.GoalRegistry?.SetSessionId(_run.SessionId);
        _deps.OptionalServices?.Core.CronTaskStore?.SetSessionId(_run.SessionId);
        _deps.OptionalServices?.DreamTaskRegistry?.SetSessionId(_run.SessionId);
        var mainAgent = EngineAgentFactory.CreateMainAgent(optionalServices?.Core.ServiceProvider, _run.SessionObjectId);
        var outputChannelManager = optionalServices?.Core.ServiceProvider?.GetService<JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager>();
        var consumerOutputChannel = mainAgent is null ? outputChannelManager : null;
        var initOptions = BuildAgentInitOptions(optionalServices, agentMode, _run.SessionId, includePartialMessages);
        var eventConsumer = agentMode
            ? new CliEventConsumer(agentMode: true, init: initOptions)
            : new CliEventConsumer(consumerOutputChannel);
        _eventConsumer = agentMode ? eventConsumer : null;
        _controller = new SessionController(
            chatService, eventConsumer, _deps.TurnDiffService, _run.SessionId,
            optionalServices?.Core.ServiceProvider, mainAgent: mainAgent);
        _commandServices = BuildCommandServices(chatService, codeService, planService, eventConsumer);
        _cmdMap = new CmdMap(_deps.CommandRegistry, _deps.ToolRegistry);
    }

    private SdkSessionInitOptions BuildAgentInitOptions(EngineServiceContext? optionalServices, bool agentMode, SessionId sessionId, bool includePartialMessages) {
        System.Collections.Generic.IReadOnlyList<string>? toolNames = null;
        if (agentMode) toolNames = TryGetToolNames();
        var modelId = optionalServices?.Core.WorkflowConfig?.Provider.ModelId
            ?? System.Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue())
            ?? "unknown";
        System.Collections.Generic.IReadOnlyList<string>? agents = null;
        System.Collections.Generic.IReadOnlyList<string>? slashCommands = null;
        System.Collections.Generic.IReadOnlyList<Cli.Output.SdkPlugin>? plugins = null;
        string? outputStyle = null;
        string? fastModeState = null;
        if (agentMode && optionalServices?.Core.ServiceProvider is not null) {
            agents = TryGetAgentNames(optionalServices);
            slashCommands = TryGetSlashCommands(optionalServices);
            plugins = TryGetPlugins(optionalServices);
            outputStyle = optionalServices.Core.WorkflowConfig?.OutputStyle;
            if (optionalServices.FastModeService is { } fm) fastModeState = fm.IsFastModeActive ? "on" : "off";
        }
        return new SdkSessionInitOptions {
            SessionId = sessionId, Tools = toolNames, Model = modelId, Agents = agents,
            SlashCommands = slashCommands, OutputStyle = outputStyle,
            Plugins = plugins, FastModeState = fastModeState, IncludePartialMessages = includePartialMessages
        };
    }

    private System.Collections.Generic.IReadOnlyList<string>? TryGetToolNames() {
        try {
        // style-allow: sync-block — CLI 会话构造边界，进入异步流程前必须取得工具清单
            var toolInfos = _deps.ToolRegistry.GetAllToolInfosAsync().GetAwaiter().GetResult();
            return toolInfos.Select(t => t.Name).OrderBy(n => n).ToList();
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[CliSession] 获取工具列表失败，system/init tools 将为空");
            return null;
        }
    }

    private System.Collections.Generic.IReadOnlyList<string>? TryGetAgentNames(EngineServiceContext optionalServices) {
        try {
            var agentService = optionalServices.Core.ServiceProvider?.GetService<IAgentService>();
        // style-allow: sync-block — CLI 会话构造边界，进入异步流程前必须取得 agent 类型
            if (agentService is null) return null;
            var agentTypes = agentService.GetAvailableAgentTypesAsync().GetAwaiter().GetResult();
            return agentTypes.Select(a => a.Name).OrderBy(n => n).ToList();
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[CliSession] 获取子代理列表失败，system/init agents 将为空");
            return null;
        }
    }

    private System.Collections.Generic.IReadOnlyList<string>? TryGetSlashCommands(EngineServiceContext optionalServices) {
        try {
            var slashCatalog = optionalServices.Core.ServiceProvider?.GetService<ISlashCommandCatalog>() ?? new GeneratedSlashCommandCatalog();
            return slashCatalog.ByCategory.SelectMany(kv => kv.Value.Select(c => c.Name)).OrderBy(n => n).ToList();
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[CliSession] 获取斜杠命令列表失败，system/init slash_commands 将为空");
            return null;
        }
    }

    private System.Collections.Generic.IReadOnlyList<Cli.Output.SdkPlugin>? TryGetPlugins(EngineServiceContext optionalServices) {
        try {
            var pluginManager = optionalServices.Core.PluginManager;
            return pluginManager?.LoadedPluginNames.Select(name => new Cli.Output.SdkPlugin { Name = name }).ToList();
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[CliSession] 获取插件列表失败，system/init plugins 将为空");
            return null;
        }
    }

    private CommandServices BuildCommandServices(IChatService chatService, ICodeService codeService, IPlanService planService, CliEventConsumer eventConsumer) {
        var optionalServices = _deps.OptionalServices;
        return new CommandServices {
            ChatService = chatService,
            CodeService = codeService,
            PlanService = planService,
            ServiceProvider = optionalServices?.Core.ServiceProvider,
            ToolRegistry = _deps.ToolRegistry,
            CommandRegistry = _deps.CommandRegistry,
            GoalEngine = optionalServices?.Core.GoalEngine,
            GoalRegistry = optionalServices?.Core.GoalRegistry,
            CronTaskStore = optionalServices?.Core.CronTaskStore,
            SimpleModeService = optionalServices?.Core.SimpleModeService,
            BriefModeService = optionalServices?.Core.BriefModeService ?? optionalServices?.Core.ServiceProvider?.GetService<IBriefModeService>(),
            HookConfigurationManager = optionalServices?.Core.HookConfigurationManager,
            PluginManager = optionalServices?.Core.PluginManager,
            BridgeClient = optionalServices?.Core.BridgeClient,
            WorkflowConfig = optionalServices?.Core.WorkflowConfig,
            ExecutionSettingsProvider = optionalServices?.Core.ExecutionSettingsProvider,
            MemoryManagementService = optionalServices?.Core.MemoryManagementService,
            TaskService = optionalServices?.Core.TaskService,
            TodoService = optionalServices?.Core.TodoService,
            UsageTracker = optionalServices?.Core.UsageTracker,
            PermissionManager = optionalServices?.Core.PermissionManager,
            ThinkingStore = optionalServices?.Core.ThinkingStore ?? optionalServices?.Core.ServiceProvider?.GetService<IThinkingStore>(),
            RateLimitTracker = optionalServices?.Core.RateLimitTracker ?? optionalServices?.Core.ServiceProvider?.GetService<IRateLimitTracker>(),
            WorkflowTaskExecutor = optionalServices?.Core.WorkflowTaskExecutor ?? optionalServices?.Core.ServiceProvider?.GetService<IWorkflowTaskExecutor>(),
            CostTracker = optionalServices?.Core.ServiceProvider?.GetService<Core.CostTracking.CostTracker>(),
            TokenStorage = optionalServices?.Core.ServiceProvider?.GetService<ITokenStorage>(),
            PkceGenerator = optionalServices?.Core.ServiceProvider?.GetService<IPkceGenerator>(),
            WorktreeService = optionalServices?.Core.ServiceProvider?.GetService<IAgentWorktreeService>(),
            ClipboardService = optionalServices?.Core.ClipboardService ?? optionalServices?.Core.ServiceProvider?.GetService<IClipboardService>(),
            WorkspaceService = optionalServices?.Core.WorkspaceService ?? optionalServices?.Core.ServiceProvider?.GetService<IWorkspaceService>(),
            FileOperationTracker = optionalServices?.Core.FileOperationTracker ?? optionalServices?.Core.ServiceProvider?.GetService<IFileOperationTracker>(),
            TurnDiffProvider = _deps.TurnDiffService,
            SessionTagService = optionalServices?.Core.SessionTagService ?? optionalServices?.Core.ServiceProvider?.GetService<ISessionTagService>(),
            WebService = optionalServices?.Core.ServiceProvider?.GetService<IWebService>(),
            EventConsumer = eventConsumer,
            FileSystem = _deps.Fs,
        };
    }

    /// <summary>
    /// 覆盖会话 ID — 恢复历史会话时调用，将 sessionId 设为原会话 ID，
    /// 同步更新 GoalEngine/GoalRegistry 的会话隔离标识，使持久化状态关联到原会话。
    /// </summary>
    public void OverrideSessionId(SessionId sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);
        _run.SessionId = sessionId;
        _eventConsumer?.UpdateSessionId(sessionId);
        _deps.OptionalServices?.Core.GoalEngine?.SetSessionId(sessionId);
        _deps.OptionalServices?.Core.GoalRegistry?.SetSessionId(sessionId);
        _deps.OptionalServices?.Core.CronTaskStore?.SetSessionId(sessionId);
        _deps.OptionalServices?.DreamTaskRegistry?.SetSessionId(sessionId);

        // ADR 0151 双向绑定: 宿主退出时取消所有后台任务（防止孤儿 bash 子进程）
        AppDomain.CurrentDomain.ProcessExit += (_, _) => {
            try { _run.BackgroundCts.Cancel(); } catch (ObjectDisposedException ex) { Diag.WriteLifecycle($"[DIAG-CLI] ProcessExit 取消后台任务异常: {ex.Message}"); }
        };
    }

    /// <summary>
    /// 停止所有后台任务 — 宿主退出时调用，取消后台任务防止孤儿 bash 子进程（ADR 0151 双向绑定）
    /// </summary>
    public void StopBackgroundTasks() => _run.BackgroundCts.Cancel();

    /// <summary>
    /// 初始化 — 加载自定义命令
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default) {
        var loader = new CustomCommandLoader(_deps.Fs);
        var workingDir = _deps.Fs.GetCurrentDirectory();
        var projectCommands = await loader.LoadProjectCommandsAsync(workingDir, cancellationToken).ConfigureAwait(false);
        var userCommands = await loader.LoadUserCommandsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var cmd in projectCommands) _deps.CommandRegistry.Register(new CustomChatCommand(cmd));
        foreach (var cmd in userCommands) _deps.CommandRegistry.Register(new CustomChatCommand(cmd));

        if (_deps.OptionalServices?.TranscriptService is { } transcriptSvc) {
            try {
                await transcriptSvc.EnsureSessionAsync(_run.SessionId, new SessionInfo {
                    Id = _run.SessionId.Value,
                    ProjectPath = workingDir,
                    ModelId = Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue()) ?? string.Empty,
                    Vendor = Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue()) ?? string.Empty,
                    CreatedAt = _run.SessionStartedAt
                }, cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                _deps.Logger?.LogWarning(ex, "[CliSession] 保存 SessionInfo 失败");
            }
        }

        // TASK073 Phase 3 — 初始化后发送当前认证状态（对齐基准侧 print.ts:4504-4517）
        // NDJSON 模式下输出 auth_status 事件；非 NDJSON 模式 _eventConsumer 为 null，静默跳过
        _eventConsumer?.OnAuthStatus(isAuthenticating: false);
    }

    /// <summary>
    /// 获取所有已注册命令的信息
    /// </summary>
    public IEnumerable<ChatCommandInfo> GetCommandInfos() => _deps.CommandRegistry.GetCommandInfos();

    /// <summary>
    /// 停止会话
    /// </summary>
    public void Stop() => IsRunning = false;

    /// <summary>
    /// 处理用户输入 — 命令或聊天消息
    /// </summary>
    public async Task ProcessUserInputAsync(string input, CancellationToken cancellationToken = default) {
        if (!IsRunning) return;
        if (string.IsNullOrWhiteSpace(input)) return;

        // 去除 BOM 前缀（PowerShell 管道 UTF-8 可能带 BOM）
        if (input.Length > 0 && input[0] == '\uFEFF')
            input = input[1..];

        var isCommandInput = JoinCode.ChatCommands.SlashCommandInput.IsCommandInput(input);
        var telemetry = _deps.OptionalServices?.Core.ServiceProvider?.GetService<ITelemetryService>();
        var span = telemetry?.StartSpan(
            isCommandInput ? $"cli.command{input.Split(' ')[0]}" : "cli.chat",
            TelemetrySpanKind.Server);
        span?.SetTag("input.length", input.Length);
        span?.SetTag("session.id", _run.SessionId.Value);

        try {
            if (isCommandInput) {
                await HandleCommandAsync(input, cancellationToken).ConfigureAwait(false);
            } else if (Cli.Commands.Prefix.PrefixCommandRouter.IsPrefixCommand(input)) {
                await HandlePrefixCommandAsync(input, cancellationToken).ConfigureAwait(false);
            } else {
                _deps.TurnDiffService.RecordUserPrompt(input);
                await StreamResponseAsync(input, cancellationToken).ConfigureAwait(false);
            }
        } catch (Exception ex) {
            span?.SetTag("error", true);
            span?.SetTag("error.message", ex.Message);
            telemetry.RecordError(isCommandInput ? "command" : "chat", ex, new Dictionary<string, string> {
                ["command"] = isCommandInput ? input.SafeTruncate(40) : string.Empty,
                ["phase"] = "unhandled",
                ["session_id"] = _run.SessionId.Value,
            });
            throw;
        }
    }

    private async Task HandlePrefixCommandAsync(string input, CancellationToken cancellationToken) {
        Diag.WriteLifecycle($"[DIAG-CLI] HandlePrefixCommandAsync entry: input='{(input.SafeTruncate(60))}'");

        var context = new PrefixCommandContext {
            Services = new CommandServiceProvider(_commandServices, _deps.OptionalServices?.Core.ServiceProvider),
            CancellationToken = cancellationToken,
        };

        var result = await Cli.Commands.Prefix.PrefixCommandRouter.ExecuteAsync(input, context, cancellationToken).ConfigureAwait(false);
        if (!result.Handled) {
            TerminalHelper.WriteLine($"未识别的前缀命令: {input}");
            return;
        }

        TerminalHelper.WriteLine(result.Output);

        if (result.ShouldInjectToAi) {
            _deps.TurnDiffService.RecordUserPrompt(input);
            await StreamResponseAsync(result.Output, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleCommandAsync(string input, CancellationToken cancellationToken) {
        Diag.WriteLifecycle($"[DIAG-CLI] HandleCommandAsync entry: input='{(input.SafeTruncate(60))}'");
        var telemetry = _deps.OptionalServices?.Core.ServiceProvider?.GetService<ITelemetryService>();
        var parseResult = _deps.CommandRegistry.Parse(input);
        if (!parseResult.IsSuccess) {
            HandleParseFailure(input, parseResult, telemetry);
            return;
        }
        Diag.WriteLifecycle($"[DIAG-CLI] Parse OK, commandName={parseResult.CommandName}, arguments={parseResult.Arguments}");
        var descriptor = await _cmdMap.ResolveAsync(parseResult.CommandName ?? throw new InvalidOperationException("CommandName should not be null after successful parse"), cancellationToken).ConfigureAwait(false);
        var command = descriptor?.SlashCommand;
        if (command == null) {
            HandleUnknownCommand(parseResult.CommandName, telemetry);
            return;
        }
        Diag.WriteLifecycle($"[DIAG-CLI] Command resolved: name={command.Name}, type={command.GetType().FullName}");
        var context = BuildCommandContext(parseResult.Arguments, cancellationToken);
        Diag.WriteLifecycle($"[DIAG-CLI] executing command '{command.Name}', args='{parseResult.Arguments}'");
        var (result, outputText) = await ExecuteCommandCapturedAsync(command.Name, () => command.ExecuteAsync(context), telemetry, cancellationToken).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-CLI] command '{command.Name}' outputLen={outputText.Length}, outputPreview='{(outputText.SafeTruncate(200))}'");
        if (!string.IsNullOrWhiteSpace(outputText)) {
            _eventConsumer?.OnLocalCommandOutput(outputText.TrimEnd());
            TerminalHelper.WriteLine(outputText.TrimEnd());
        }
        if (!result.ShouldContinue) {
            Diag.WriteLifecycle($"[DIAG-CLI] command '{command.Name}' ShouldContinue=false, calling Stop()");
            Stop();
        }
    }

    private void HandleParseFailure(string input, ChatCommandParseResult parseResult, ITelemetryService? telemetry) {
        Diag.WriteLifecycle($"[DIAG-CLI] Parse FAILED for: '{input}', error={parseResult.ErrorMessage}");
        var parseError = $"解析失败: {parseResult.ErrorMessage}";
        TerminalHelper.WriteLine(parseError);
        _eventConsumer?.OnLocalCommandOutput(parseError);
        telemetry.RecordError("command", parseError, new Dictionary<string, string> {
            ["command"] = parseResult.CommandName ?? input.SafeTruncate(40),
            ["phase"] = "parse",
        });
    }

    private void HandleUnknownCommand(string? commandName, ITelemetryService? telemetry) {
        var allCommands = _deps.CommandRegistry.GetAllCommands().Keys.OrderBy(k => k).ToArray();
        Diag.WriteLifecycle($"[DIAG-CLI] Command NOT FOUND: '{commandName}', registeredCount={allCommands.Length}, registered=[{string.Join(", ", allCommands)}]");
        var unknownMessage = ShowUnknownCommandHelp(commandName ?? string.Empty);
        telemetry.RecordError("command", unknownMessage, new Dictionary<string, string> {
            ["command"] = commandName ?? "unknown",
            ["phase"] = "unknown",
        });
    }

    private ChatCommandContext BuildCommandContext(string arguments, CancellationToken cancellationToken) {
        return new ChatCommandContext {
            Arguments = arguments,
            CancellationToken = cancellationToken,
            SessionStartedAt = _run.SessionStartedAt,
            SessionId = _run.SessionId,
            Services = new CommandServiceProvider(_commandServices, _deps.OptionalServices?.Core.ServiceProvider),
            ClearScreen = () => {
                try { System.Console.Clear(); } catch (IOException ex) { _deps.Logger?.LogWarning(ex, "清屏失败"); }
            },
            Confirm = ConfirmInTerminal,
            Prompt = Core.Utils.TestEnvironmentDetector.IsNonInteractive ? null : PromptInTerminal,
            ReadPassword = Core.Utils.TestEnvironmentDetector.IsNonInteractive ? null : ReadPasswordInTerminal
        };
    }

    private static bool ConfirmInTerminal(string msg) {
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine($"{msg}（非交互模式自动拒绝）");
            return false;
        }
        TerminalHelper.WriteRaw(msg + " (y/N) ");
        return TerminalHelper.ReadLine()?.ToLowerInvariant() == "y";
    }

    private static string? PromptInTerminal(string msg) {
        TerminalHelper.WriteRaw(msg);
        return TerminalHelper.ReadLine();
    }

    private static string ReadPasswordInTerminal(string prompt) {
        TerminalHelper.WriteRaw(prompt);
        var password = new StringBuilder();
        while (true) {
            var key = TerminalHelper.ReadKey(true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) {
                if (password.Length > 0) password.Remove(password.Length - 1, 1);
            } else {
                password.Append(key.KeyChar);
            }
        }
        TerminalHelper.NewLine();
        return password.ToString();
    }

    private async Task<(ChatCommandResult Result, string OutputText)> ExecuteCommandCapturedAsync(string commandName, Func<Task<ChatCommandResult>> execute, ITelemetryService? telemetry, CancellationToken cancellationToken) {
        var originalOut = TerminalHelper.Out;
        var commandOutput = new StringBuilder();
        await using var commandWriter = new System.IO.StringWriter(commandOutput);
        TerminalHelper.SetOut(commandWriter);
        ChatCommandResult result;
        using var errorTelemetryScope = ChatCommandErrorTelemetry.Begin(telemetry, commandName);
        try {
            if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                result = await execute().ConfigureAwait(false);
            } else {
                var execTask = execute();
                var timeoutTask = Task.Delay(FeatureFlagCatalog.GetTimeSpan("CliSession.DelayMs"), cancellationToken);
                if (await Task.WhenAny(execTask, timeoutTask).ConfigureAwait(false) == timeoutTask) {
                    var taskId = Guid.NewGuid().ToString("N")[..8];
                    commandOutput.Append($"命令执行超过 5s，已转后台 (任务ID: {taskId})\n");
                    commandOutput.Append("使用 /tasks 查看任务状态\n");
                    _ = ObserveBackgroundCommandAsync(execTask, originalOut, TaskId.From(taskId), commandName);
                    result = ChatCommandResult.Continue();
                } else {
                    result = await execTask.ConfigureAwait(false);
                }
            }
            Diag.WriteLifecycle($"[DIAG-CLI] command '{commandName}' returned: ShouldContinue={result.ShouldContinue}, resultType={result.GetType().FullName}");
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[DIAG-CLI] command '{commandName}' THREW {ex.GetType().Name}: {ex.Message}");
            telemetry.RecordError("command", ex, new Dictionary<string, string> {
                ["command"] = commandName,
                ["phase"] = "execute",
            });
            throw;
        } finally {
            TerminalHelper.SetOut(originalOut);
            commandWriter.Flush();
        }
        return (result, commandOutput.ToString());
    }

    private Task ObserveBackgroundCommandAsync(Task execTask, TextWriter originalOut, TaskId taskId, string commandName) =>
        execTask.ContinueWith(t => {
            try {
                originalOut.WriteLine(t.IsFaulted
                    ? $"[后台任务 {taskId}] 失败: {t.Exception?.InnerException?.Message}"
                    : $"[后台任务 {taskId}] 完成");
                originalOut.Flush();
            } catch (Exception bgEx) {
                Diag.WriteLifecycle($"[DIAG-CLI] 后台任务 {taskId} 输出异常: {bgEx.Message}");
            }

            if (t.IsFaulted) {
                ReportBackgroundCommandFailure(t.Exception?.InnerException ?? t.Exception, commandName, taskId);
            }
        }, TaskScheduler.Default);

    private void ReportBackgroundCommandFailure(Exception? failure, string commandName, TaskId taskId) {
        var telemetry = _deps.OptionalServices?.Core.ServiceProvider?.GetService<ITelemetryService>();
        telemetry.RecordError(
            "command",
            failure ?? new InvalidOperationException("后台任务失败"),
            new Dictionary<string, string> {
                ["command"] = commandName,
                ["phase"] = "background",
                ["task_id"] = taskId.Value,
            });
    }

    private string ShowUnknownCommandHelp(string commandName) {
        // 与 TUI/桥接宿主同一口径：单行提示 + 拼写近邻建议，不再把全部命令灌进终端
        var message = _deps.CommandRegistry.TrySuggestClosestCommandName(commandName, out var suggestion)
            ? $"未知命令: /{commandName}（是否想输入 /{suggestion}？输入 /help 查看可用命令）"
            : $"未知命令: /{commandName}（输入 /help 查看可用命令）";
        TerminalHelper.WriteLine(message);
        _eventConsumer?.OnLocalCommandOutput(message);
        return message;
    }

    private async Task StreamResponseAsync(string input, CancellationToken cancellationToken) {
        Diag.WriteLine($"[CliSession] StreamResponseAsync entry: input='{input}'");

        var result = await _controller.StreamResponseAsync(input, cancellationToken).ConfigureAwait(false);

        if (result.Succeeded) {
            TerminalHelper.NewLine();
            LastResponse = result.Response;
            // T6：transcript 写入已下沉引擎 TranscriptPersistMiddleware（增量含工具轮次），
            // 此处不再手动 AppendEntries 双写；sessionId 同源由构造函数注入保证
        } else if (result.TimedOut) {
            Diag.WriteLine($"[CliSession] API timeout ({result.TimeoutMs}ms no response)");
            throw new TimeoutException($"API 请求超时（{result.TimeoutMs / 1000.0:F1}s 无响应）");
        } else if (result.WasCancelled) {
            Diag.WriteLine("[CliSession] OperationCanceledException (cancelled)");
            LastResponse = result.Response;
            if (!string.IsNullOrEmpty(LastResponse)) {
                TerminalHelper.NewLine();
            }
        } else {
            Diag.WriteLine($"[CliSession] Exception: {result.ErrorMessage}");
            LastResponse = result.Response;
            throw new InvalidOperationException(result.ErrorMessage ?? "LLM 请求失败", result.OriginalException);
        }
        Diag.WriteLine($"[CliSession] StreamResponseAsync done: succeeded={result.Succeeded}, responseLen={result.Response.Length}");
    }


}
