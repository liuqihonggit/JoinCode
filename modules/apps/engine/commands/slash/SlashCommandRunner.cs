namespace JoinCode.Cli.Commands;

/// <summary>
/// 斜杠命令执行结果。
/// </summary>
/// <param name="Handled">命令是否被识别并执行（false = 未知命令）。</param>
/// <param name="ShouldContinue">false 表示命令要求退出程序（如 /exit）。</param>
/// <param name="Output">命令输出文本（Console.Out 捕获），可能为空串。</param>
/// <param name="Data">命令数据载荷透传（TASK070 C6/DSG046 — ChatCommandResult.Data 原样透传，
/// 宿主投影层据此发结构化事件；CLI 路径忽略。默认 null 不破坏既有位置构造调用）。</param>
public sealed record SlashCommandResult(bool Handled, bool ShouldContinue, string Output, object? Data = null) {
    /// <summary>未知命令的快捷构造 — 有拼写近邻时附带建议。</summary>
    public static SlashCommandResult Unknown(string commandName, string? suggestion = null) =>
        new(Handled: false, ShouldContinue: true,
            Output: suggestion is null
                ? $"未知命令: /{commandName}（输入 /help 查看可用命令）"
                : $"未知命令: /{commandName}（是否想输入 /{suggestion}？输入 /help 查看可用命令）");
}

/// <summary>
/// 斜杠命令执行器 — TUI/GUI 共享的唯一执行链路（消除两套实现）：
/// 解析 → CmdMap 路由（斜杠命令→MCP 工具）→ ChatCommandContext 构造 → Console.Out 捕获回显。
/// UI 差异通过回调注入：TUI 传权限对话框 Confirm，GUI 可传弹窗回调，均可为 null（默认拒绝/空输入）。
/// 线程安全：静态无状态；RunAsync 内部串行重定向 Console.Out，调用方需自行保证不并发执行命令
/// （与 TUI/GUI 的单命令队列语义一致）。
/// </summary>
public static class SlashCommandRunner {
    /// <summary>
    /// 执行斜杠命令。
    /// </summary>
    /// <param name="input">以 / 开头的完整命令输入。</param>
    /// <param name="services">引擎 DI 容器（提供 ChatCommandRegistry/IToolRegistry 及 CommandServices 所需服务）。</param>
    /// <param name="clearScreen">ClearScreen 回调（可空）。</param>
    /// <param name="confirm">Confirm 回调，返回 true 表示确认（可空，默认拒绝）。</param>
    /// <param name="prompt">Prompt 自由输入回调（可空，默认 null）。</param>
    /// <param name="readPassword">密码输入回调（可空，默认空串）。</param>
    /// <param name="beginSessionPicker">会话选择器回调（可空）：参数为选择请求与取消令牌，返回所选会话标识。</param>
    /// <param name="onExitRequested">命令要求退出程序时回调（如 /exit；可空）。</param>
    /// <param name="eventConsumer">当前回合事件消费器（TASK188 — /login 等认证命令经它上报 OnAuthStatus；
    /// null 时回退 DI 解析，旧行为不变）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<SlashCommandResult> RunAsync(
        string input,
        IServiceProvider services,
        Action? clearScreen = null,
        Func<string, bool>? confirm = null,
        Func<string, string?>? prompt = null,
        Func<string, string?>? readPassword = null,
        Func<SessionPickerRequest, CancellationToken, Task<string?>>? beginSessionPicker = null,
        Action? onExitRequested = null,
        IEventConsumer? eventConsumer = null,
        CancellationToken cancellationToken = default) {
        var telemetry = services.GetService<ITelemetryService>();
        var commandName = ExtractCommandName(input);
        try {
            return await RunCoreAsync(
                input, services, telemetry, commandName, clearScreen, confirm, prompt, readPassword,
                beginSessionPicker, onExitRequested, eventConsumer, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // 取消不是失败：不打印异常文案、不计错误遥测，保留正常结束语义
            return new SlashCommandResult(true, true, string.Empty);
        } catch (Exception ex) {
            // DI 缺失 / 节点解析失败等发生在命令执行 try 之外的异常也必须变成用户可见的命令错误，并上报遥测
            telemetry.RecordError("command", ex, new Dictionary<string, string> {
                ["command"] = commandName,
                ["phase"] = "unexpected",
            });
            return new SlashCommandResult(true, true, $"命令执行失败: {ChatCommandBase.FormatUserError(ex)}");
        }
    }

    private static async Task<SlashCommandResult> RunCoreAsync(
        string input,
        IServiceProvider services,
        ITelemetryService? telemetry,
        string commandName,
        Action? clearScreen,
        Func<string, bool>? confirm,
        Func<string, string?>? prompt,
        Func<string, string?>? readPassword,
        Func<SessionPickerRequest, CancellationToken, Task<string?>>? beginSessionPicker,
        Action? onExitRequested,
        IEventConsumer? eventConsumer,
        CancellationToken cancellationToken) {
        var nodeRegistry = services.GetRequiredService<INodeRegistry>();
        var profileManager = services.GetRequiredService<IProfileManager>();
        var categoryNodes = await nodeRegistry.GetServicesForConsumerAsync<CommandCategoryNode>(
            "command-dispatch", profileManager.Current, cancellationToken,
            // TASK100 S10（§25.7）：command-dispatch 是实例型消费点 —— 少解析一个节点 =
            // 整类斜杠命令静默消失。宁可启动失败。
            failFastOnMissing: true).ConfigureAwait(false);

        var commandRegistry = new ChatCommandRegistry();
        foreach (var node in categoryNodes) {
            foreach (var cmd in node.Commands) {
                commandRegistry.Register(cmd);
                // 节点自带分类；不回填会让 /help 把全部命令塞进"其他"（TUI/GUI 实测）
                commandRegistry.SetCategory(cmd.Name, node.Category);
            }
        }

        var toolRegistry = services.GetService<IToolRegistry>();
        var cmdMap = toolRegistry is not null ? new CmdMap(commandRegistry, toolRegistry) : null;
        // TUI/GUI 共享链路没有 CLI 的会话运行态，会话标识唯一来源是引擎 IChatContextManager —
        // 不填会让 /cost 会话费用恒 0、/status 会话ID为空、/rename /fork /resume /thinkback 拿空 ID 落盘
        var chatContext = services.GetService<IChatContextManager>();
        var sessionId = chatContext?.SessionId ?? string.Empty;

        var parseResult = commandRegistry.Parse(input);
        if (!parseResult.IsSuccess) {
            var parseError = $"解析失败: {parseResult.ErrorMessage}";
            telemetry.RecordError("command", parseError, new Dictionary<string, string> {
                ["command"] = commandName,
                ["phase"] = "parse",
            });
            return new SlashCommandResult(true, true, parseError);
        }

        var commandNameFromParse = parseResult.CommandName;
        if (commandNameFromParse is null)
            return new SlashCommandResult(false, true, string.Empty);
        commandName = commandNameFromParse;

        // 路由 — 先查斜杠命令，再查 MCP 工具
        CmdDescriptor? descriptor = null;
        if (cmdMap is not null) {
            try {
                descriptor = await cmdMap.ResolveAsync(commandName, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                return new SlashCommandResult(true, true, string.Empty);
            } catch (Exception ex) {
                telemetry.RecordError("command", ex, new Dictionary<string, string> {
                    ["command"] = commandName,
                    ["phase"] = "route",
                });
                return new SlashCommandResult(true, true, $"命令路由失败: {ChatCommandBase.FormatUserError(ex)}");
            }
        }

        var command = descriptor?.SlashCommand;
        if (command is null) {
            var suggestion = commandRegistry.TrySuggestClosestCommandName(commandName, out var closest) ? closest : null;
            var unknown = SlashCommandResult.Unknown(commandName, suggestion);
            telemetry.RecordError("command", unknown.Output, new Dictionary<string, string> {
                ["command"] = commandName,
                ["phase"] = "unknown",
            });
            return unknown;
        }

        var context = new ChatCommandContext {
            Arguments = parseResult.Arguments,
            CancellationToken = cancellationToken,
            SessionId = sessionId,
            SessionStartedAt = chatContext?.SessionStartedAtUtc ?? DateTime.UtcNow,
            Services = BuildCommandServiceProvider(services, commandRegistry, toolRegistry, eventConsumer),
            ClearScreen = clearScreen,
            Confirm = confirm,
            Prompt = prompt,
            ReadPassword = readPassword,
            BeginSessionPicker = beginSessionPicker,
        };

        // 捕获命令输出 — 重定向 Console.Out 到 StringBuilder（对齐 CLI/TUI 既有行为）
        var commandOutput = new StringBuilder();
        var originalOut = System.Console.Out;
        await using var commandWriter = new System.IO.StringWriter(commandOutput);
        var shouldContinue = true;
        object? commandData = null;
        using var errorTelemetryScope = ChatCommandErrorTelemetry.Begin(telemetry, commandName);
        try {
            System.Console.SetOut(commandWriter);
            var result = await command.ExecuteAsync(context).ConfigureAwait(false);
            shouldContinue = result.ShouldContinue;
            commandData = result.Data;
        } catch (OperationCanceledException) {
            // 用户主动打断（TUI Esc / Ctrl+C）不是失败：保留已产出的部分输出，不补英文异常文案
            return new SlashCommandResult(true, true, commandOutput.ToString().TrimEnd());
        } catch (Exception ex) {
            telemetry.RecordError("command", ex, new Dictionary<string, string> {
                ["command"] = commandName,
                ["phase"] = "execute",
            });
            // 半截输出不能丢 —— 旧实现整段替换成「命令执行失败: {ex.Message}」，
            // 已经打印的进度/表格全被抹掉，且 ex.Message 常是英文 .NET 文案（如 A task was canceled.）
            var partial = commandOutput.ToString().TrimEnd();
            var failure = $"命令执行失败: {ChatCommandBase.FormatUserError(ex)}";
            return new SlashCommandResult(true, true,
                partial.Length == 0 ? failure : $"{partial}{Environment.NewLine}{failure}");
        } finally {
            System.Console.SetOut(originalOut);
            commandWriter.Flush();
        }

        if (!shouldContinue)
            onExitRequested?.Invoke();

        return new SlashCommandResult(true, shouldContinue, commandOutput.ToString().TrimEnd(), commandData);
    }

    /// <summary>从输入提取命令名用于错误遥测标签（解析失败时也能定位用户在敲哪条命令）。</summary>
    private static string ExtractCommandName(string input) {
        var trimmed = input.TrimStart();
        if (trimmed.StartsWith('/')) {
            trimmed = trimmed[1..];
        }

        var separator = trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        var name = separator >= 0 ? trimmed[..separator] : trimmed;
        return string.IsNullOrEmpty(name) ? "unknown" : name;
    }

    /// <summary>
    /// 构造命令服务包 — 从 DI 解析 CommandServices 必需依赖并包装为轻量 IServiceProvider。
    /// 缺少必需服务时抛出含明确指引的异常（而非 NRE）。
    /// </summary>
    private static IServiceProvider BuildCommandServiceProvider(
        IServiceProvider services,
        ChatCommandRegistry commandRegistry,
        IToolRegistry? toolRegistry,
        IEventConsumer? eventConsumer = null) {
        var chatService = services.GetService<IChatService>()
            ?? throw new InvalidOperationException("引擎未就绪：DI 中缺少 IChatService，无法执行斜杠命令");
        var codeService = services.GetService<ICodeService>()
            ?? throw new InvalidOperationException("引擎未就绪：DI 中缺少 ICodeService，无法执行斜杠命令");
        var planService = services.GetService<IPlanService>()
            ?? throw new InvalidOperationException("引擎未就绪：DI 中缺少 IPlanService，无法执行斜杠命令");
        var fs = services.GetService<IFileSystem>()
            ?? IO.FileSystem.FileSystemFactory.Create();

        var commandServices = new CommandServices {
            ChatService = chatService,
            CodeService = codeService,
            PlanService = planService,
            FileSystem = fs,
            ServiceProvider = services,
            ToolRegistry = toolRegistry,
            CommandRegistry = commandRegistry,
            GoalEngine = services.GetService<IGoalEngine>(),
            GoalRegistry = services.GetService<IGoalRegistry>(),
            CronTaskStore = services.GetService<ICronTaskStore>(),
            SimpleModeService = services.GetService<ISimpleModeService>(),
            BriefModeService = services.GetService<IBriefModeService>(),
            HookConfigurationManager = services.GetService<IHookConfigurationManager>(),
            PluginManager = services.GetService<IPluginManager>(),
            WorkflowConfig = services.GetService<WorkflowConfig>(),
            ExecutionSettingsProvider = services.GetService<IExecutionSettingsProvider>(),
            MemoryManagementService = services.GetService<IMemoryManagementService>(),
            TaskService = services.GetService<ITaskService>(),
            TodoService = services.GetService<ITodoService>(),
            UsageTracker = services.GetService<IUsageTracker>(),
            PermissionManager = services.GetService<IAgentPermissionManager>(),
            ThinkingStore = services.GetService<IThinkingStore>(),
            RateLimitTracker = services.GetService<IRateLimitTracker>(),
            WorkflowTaskExecutor = services.GetService<IWorkflowTaskExecutor>(),
            ClipboardService = services.GetService<IClipboardService>(),
            WorkspaceService = services.GetService<IWorkspaceService>(),
            FileOperationTracker = services.GetService<IFileOperationTracker>(),
            SessionTagService = services.GetService<ISessionTagService>(),
            WebService = services.GetService<IWebService>(),
            CostTracker = services.GetService<Core.CostTracking.CostTracker>(),
            TokenStorage = services.GetService<ITokenStorage>(),
            PkceGenerator = services.GetService<IPkceGenerator>(),
            WorktreeService = services.GetService<IAgentWorktreeService>(),
            BridgeClient = services.GetService<BridgeClient>(),
            EventConsumer = eventConsumer ?? services.GetService<IEventConsumer>(),
        };

        return new CommandServiceProvider(commandServices, services);
    }
}