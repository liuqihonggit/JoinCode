namespace JoinCode;

/// <summary>
/// 程序入口点 — 显式声明应用启动流程
/// </summary>
partial class Program {
    static async Task<int> Main(string[] args) {
        // DPI 感知优先声明：屏幕指标/光标坐标/BitBlt 统一为物理像素，避免 DPI 虚拟化错位（TASK343）。
        Hands.Desktop.Native.DpiAwareness.Enable();
        var swTotal = PerfTimer.Start("Program.Main 总耗时");
        args = RestoreMsysPathExpansion(args);
        if (await TryRunSelftestAsync(args).ConfigureAwait(false) is { } selftestCode) return selftestCode;
        if (await PrepareProcessAsync(args).ConfigureAwait(false) is { } prepareError) return prepareError;
        InstallGlobalExceptionHandlers();
        using var globalJob = CreateGlobalJobObject();
        var preflightError = ValidatePreflightArgs(args);
        if (preflightError is not null) return preflightError.Value;

        var ctx = new MainRunContext();
        try {
            return await RunMainBodyAsync(args, ctx, swTotal).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // P2-7: 用户取消（Ctrl+C）或网络请求取消 — 静默退出，退出码 130 = POSIX 中断约定
            return (int)ExitCode.Interrupted;
        } catch (TimeoutException ex) {
            return HandleTimeoutException(ex, ctx);
        } catch (ConfigurationException ex) {
            return HandleConfigurationException(ex, ctx);
        } catch (UriFormatException ex) {
            return HandleUriFormatException(ex, ctx);
        } catch (NotSupportedException ex) when (ex.Message.Contains("scheme", StringComparison.OrdinalIgnoreCase)) {
            return HandleUnsupportedSchemeException(ex, ctx);
        } catch (Exception ex) when (ex is OutOfMemoryException or TypeInitializationException) {
            // P2-7: 不可恢复异常 — 记录日志后 rethrow 让进程崩溃（继续运行可能损坏数据）
            await WriteErrorLogAsync(ex, fatal: true, logger: ctx.Logger).ConfigureAwait(false);
            throw;
        } catch (Exception ex) {
            return await HandleGeneralExceptionAsync(ex, ctx).ConfigureAwait(false);
        } finally {
            await UnregisterHubAgentAsync().ConfigureAwait(false);
        }
    }

    private sealed class MainRunContext {
        public CommandLineOptions? Options;
        public ILogger<Program>? Logger;
    }

    private static async Task<int?> TryRunSelftestAsync(string[] args) {
        // 真机验收入口 — 直接复用 TUI 宿主的非交互探针，不经过参数解析/引擎双组装
        if (args is ["--selftest-tui"])
            return await NativeTui.Host.Program.RunSelftestAsync().ConfigureAwait(false);
        if (args is ["--selftest-tui-turn"])
            return await NativeTui.Host.Program.RunSelftestTurnAsync().ConfigureAwait(false);
        if (args is ["--selftest-tui-commands"])
            return await NativeTui.Host.Program.RunSelftestCommandsAsync().ConfigureAwait(false);
        if (args is ["--selftest-tui-background"])
            return await NativeTui.Host.Program.RunSelftestBackgroundAsync().ConfigureAwait(false);
        if (args is ["--selftest-input"])
            return await NativeTui.Host.Program.RunSelftestInputAsync().ConfigureAwait(false);
        if (args is ["--probe-terminal-input"])
            return await NativeTui.Host.Program.RunTerminalInputProbeAsync().ConfigureAwait(false);
        if (args is ["--selftest-crossproc"])
            return await CrossProcessSelftest.RunParentAsync().ConfigureAwait(false);
        if (args.Length == 6 && args[0] == "--selftest-crossproc" && args[1] == "worker")
            return await CrossProcessSelftest.RunWorkerAsync(args[2], args[3], WorkerId.From(args[4]), args[5]).ConfigureAwait(false);
        return null;
    }

    private static async Task<int?> PrepareProcessAsync(string[] args) {
        var sw0 = PerfTimer.Start("NativeDllBootstrapper");
        // 原生 DLL 引导 — 从嵌入资源释放到临时目录并注册搜索路径（必须在任何 P/Invoke 之前）
        await Entry.Startup.NativeDllBootstrapper.InitializeAsync().ConfigureAwait(false);
        sw0?.Stop();
        var sw1 = PerfTimer.Start("CaptureStartupWindow");
        // 启动时捕获前台窗口 — 此时前台窗口最可能是 jcc 自己的终端窗口
        Hands.Desktop.Win32WindowShakeService.CaptureStartupWindow();
        sw1?.Stop();
        // 密钥红线检查 — 禁止在命令行参数中传递 API Key
        var secretWarning = Cli.Output.ApiKeyRedLine.CheckArgsForSecrets(args);
        if (secretWarning is null) return null;
        return ReportArgParseError(args, secretWarning);
    }

    private static int? ValidatePreflightArgs(string[] args) {
        // --await N: 全局超时计时器 — 在子命令路由之前启动；无效值直接报错避免静默降级(BUG#4)
        var awaitError = ValidateAwaitArg(args);
        if (awaitError is not null) return ReportArgParseError(args, awaitError);
        // --permission-mode / --format 值验证 — 无效值直接报错(BUG#5/BUG#6)
        var enumError = ValidateEnumArgs(args);
        if (enumError is not null) return ReportArgParseError(args, enumError);
        // --quiet / -q: 静默模式 — 抑制 Warning 和 Info 输出(BUG#3)
        var isQuiet = Array.IndexOf(args, CliArgCliOptionConstants.QuietLongName) >= 0 || Array.IndexOf(args, "-q") >= 0;
        App.ErrorConsole.IsQuiet = isQuiet;
        if (isQuiet) Environment.SetEnvironmentVariable("JCC_LOG_LEVEL", "Error");
        return null;
    }

    internal static int ReportArgParseError(string[] args, string message) {
        Cli.TerminalHelper.Init();
        if (IsStructuredOutputFromArgs(args))
            WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.ArgParseError(message), IsNdjsonFromArgs(args));
        else
            App.ErrorConsole.StructuredError(Cli.Output.CliErrorCatalog.ArgParseError(message));
        return (int)ExitCode.ArgumentParseError;
    }

    private static async Task<int> RunMainBodyAsync(string[] args, MainRunContext ctx, PerfStopwatch? swTotal) {
        await using var earlyAwaitTimer = StartEarlyAwaitTimer(args);
        Cli.TerminalHelper.Init();
        JoinCode.Abstractions.Shell.CommandTerminal.SetConsole(new CliCommandConsole());
        // JCC 统一协议入口（ADR 0271 / TASK424）：早于参数解析与子命令路由拦截 --jcc-schema
        if (App.Protocol.ProtocolCommand.TryHandle(args, out var protocolExitCode)) return protocolExitCode;
        var discoveryExitCode = await App.Protocol.ProtocolDiscoveryCommand.TryHandleAsync(args).ConfigureAwait(false);
        if (discoveryExitCode is { } discoveryCode) return discoveryCode;
        var completionExitCode = await App.Protocol.ProtocolCompletionCommand.TryHandleAsync(args).ConfigureAwait(false);
        if (completionExitCode is { } completionCode) return completionCode;
        if (App.Protocol.ProtocolConfigCommand.TryHandle(args, out var configExitCode)) return configExitCode;
        if (App.Protocol.ProtocolObjectCommand.TryHandle(args, out var objectExitCode)) return objectExitCode;
        var routeResult = await RouteBeforeCommandAsync(args, ctx).ConfigureAwait(false);
        if (routeResult is not null) return routeResult.Value;
        if (ctx.Options is not { } options) throw new InvalidOperationException("CommandLineOptions was not initialized");
        var optionError = ValidateParsedOptions(args, options);
        if (optionError is not null) return optionError.Value;

        // 早期超时计时器已完成使命（子命令路由已过），主路径计时器接管 — 避免双重超时输出
        earlyAwaitTimer?.Dispose();
        await using var awaitTimer = StartAwaitTimer(options, options.IsStructuredOutputMode, ctx.Logger);
        var fs = IO.FileSystem.FileSystemFactory.Create();
        // ADR 0254：上次自动更新已下载整包 → 交互启动（非 -p）在拉起 Hub / 显示 TUI 前启动更新器并退出
        if (!options.IsNonInteractiveMode && await IO.Services.Update.PendingUpdateBootstrap.TryApplyAsync(fs).ConfigureAwait(false)) {
            Diag.WriteLine("[UPDATE] pending 更新器已拉起，本次启动退出等待替换");
            return 0;
        }
        // ADR 0155: AgentHubServer — 多 Agent 中央服务器，随首个 jcc 自动拉起独立进程
        var swHub = PerfTimer.Start("EnsureHubServerAsync");
        await HubLaunchCoordinator.EnsureHubServerAsync(options, fs).ConfigureAwait(false);
        swHub?.Stop();
        // ADR 0155: 注册当前 jcc 实例到 Hub 服务端，启动心跳+消息接收
        var swHubReg = PerfTimer.Start("RegisterHubAgentAsync");
        await using var hubAgent = await HubLaunchCoordinator.RegisterHubAgentAsync(options, fs).ConfigureAwait(false);
        swHubReg?.Stop();

        // ADR 0226: 启动后台更新检查（不阻塞启动；总闸 JCC_UPDATE_CHECK + settings.update，默认 24h 一次）
        StartBackgroundUpdateCheck(fs);

        // ADR 0149: 默认(非非交互)→ TUI, 非交互(-p)→ NonInteractiveModeRunner
        if (!options.IsNonInteractiveMode) return await NativeTui.Host.Program.RunInteractiveAsync().ConfigureAwait(false);
        var swSession = PerfTimer.Start("CreateCliSessionAsync");
        var engineResult = await App.Builder.CliSessionFactory.CreateCliSessionAsync(options, fs).ConfigureAwait(false);
        swSession?.Stop();
        var config = engineResult.Config;
        _hubAgentId = config.Provider.AgentId;
        await using var host = engineResult.Host;
        ctx.Logger = host.Services.GetService<ILogger<Program>>();
        var swRun = PerfTimer.Start("NonInteractiveModeRunner.RunAsync");
        var exitCode = await Entry.NonInteractiveModeRunner.RunAsync(config, options, host).ConfigureAwait(false);
        swRun?.Stop();
        // TASK159 — 退出前排空回合钩子投递的后台工作（dream 自动整合）
        var swDrain = PerfTimer.Start("DrainBackgroundWorkAsync");
        await Entry.NonInteractiveModeRunner.DrainBackgroundWorkAsync(host.Services).ConfigureAwait(false);
        swDrain?.Stop();
        await ReportBackgroundUpdateCheckAsync().ConfigureAwait(false);
        swTotal?.Stop();
        return exitCode;
    }

    private static async Task<int?> RouteBeforeCommandAsync(string[] args, MainRunContext ctx) {
        // 1. 本地化 — 自动检测电脑配置语言（JCC_LANGUAGE可覆盖）
        Infrastructure.Localization.LocalizerInitializer.Initialize(
            JoinCode.Abstractions.Utils.LocalLanguageDetector.Detect());
        // 2. 帮助优先 — -h/--help 在 args 中时跳过子命令路由, 直接进入帮助系统
        var hasHelp = Array.IndexOf(args, "-h") >= 0 || Array.IndexOf(args, "--help") >= 0;
        var helpFormat = HelpFormat.Text;
        if (hasHelp && !TryGetHelpFormat(args, out helpFormat))
            return (int)ExitCode.ArgumentParseError;
        // 3. 子命令只识别第一个真正的位置参数；-p/--model 等选项值绝不能被当成命令
        var subCmdIndex = CliCommands.FlatSubCommandRouter.FindSubCommandIndex(args);
        if (subCmdIndex is int idx) {
            if (!hasHelp || ProtocolHelpRenderer.IsSelfHelpCommand(ProtocolRuntime.Model, args[idx]))
                return await ExecuteSubCommandAsync(args, idx).ConfigureAwait(false);
            // 非 SelfHelp 子命令的 --help 应展示该命令自己的用法，不能落到全局概览
            return App.Builder.ApplicationBuilder.ShowHelp(args[idx], helpFormat) ? 0 : 3;
        }
        // 3b. ADR 0069 承诺的 jcc doctor 入口：转成既有 slash_call 直调，
        // 避免用户被"未识别的参数 + 必须进交互界面"的错误提示带偏。
        // 只接首个位置参数；带前置全局选项的写法仍走原错误路径，由改进后的下一步文案承接。
        if (RewriteDoctorAlias(args, hasHelp) is { } doctorArgs)
            return await ExecuteSubCommandAsync(doctorArgs, 0).ConfigureAwait(false);
        // 4. 参数解析 → CommandLineOptions（后续全部使用 options，不再传递原始 args）
        // TASK100: --dump-nodes 是纯诊断命令，先于参数解析处理
        if (Array.IndexOf(args, "--dump-nodes") >= 0) return DumpNodesInfo(
            json: Array.IndexOf(args, "--json") >= 0,
            verify: Array.IndexOf(args, "--verify") >= 0);
        var swParse = PerfTimer.Start("ParseArgs");
        var options = App.Builder.ApplicationBuilder.ParseArgs(args);
        ctx.Options = options;
        swParse?.Stop();
        if (options.ShowHelp) {
            var helpTopic = GetHelpTopic(args);
            // `jcc bridge --help`：-h 在末尾 topic 为空，但前面裸位置参数是拼错的命令 → 走未知主题 exit 3
            if (helpTopic is null && CliCommands.FlatSubCommandRouter.FindUnexpectedPositional(args) is { } unknownToken)
                helpTopic = unknownToken;
            return App.Builder.ApplicationBuilder.ShowHelp(helpTopic, helpFormat) ? 0 : 3;
        }
        if (options.ShowVersion) { App.Builder.ApplicationBuilder.ShowVersion(options.IsStructuredOutputMode); return 0; }
        if (options.DumpProfile is not null) return DumpProfileInfo(options.DumpProfile);
        return null;
    }

    private static int? ValidateParsedOptions(string[] args, CommandLineOptions options) {
        // 4a. 显式空值 — `-p ""` 会在无 TTY 时进入全屏交互并无限等待，启动前直接失败
        var emptyValueError = DetectExplicitEmptyValue(args, options);
        if (emptyValueError is not null) return ReportOptionError(options, emptyValueError);
        // 4b. 解析成功后仍有裸位置参数 = 没有任何合法语义 —— 明确报错
        var unexpectedPositional = CliCommands.FlatSubCommandRouter.FindUnexpectedPositional(args);
        if (unexpectedPositional is not null) {
            var message = $"未识别的参数: {unexpectedPositional}（子命令或提示词请放在对应位置，如 jcc -p \"问题\"；斜杠命令用 jcc slash_call <命令> 直调，如 jcc slash_call doctor；用 jcc --help 查看用法）";
            return ReportOptionError(options, message);
        }
        // 阶段 3 launcher：agent shell 里启动新的 jcc 会话会自建全量权限 broker，默认拒绝
        var authorizationPipe = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.PipeVariable);
        var nestedLaunchOverride = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.AllowNestedLaunchVariable);
        if (string.IsNullOrWhiteSpace(authorizationPipe) || !string.IsNullOrWhiteSpace(nestedLaunchOverride)) return null;
        const string reason = "当前 agent shell 不允许启动新的 jcc 会话（新进程不受父 broker 的工具域约束）";
        const string next = "改用 jcc tool call / jcc mcp_call / jcc slash_call，或交由具备对应职责的代理执行";
        var conflict = CliErrorCatalog.ConflictPermissionDenied($"{reason}；{next}");
        if (options.IsStructuredOutputMode)
            WriteStructuredErrorToStdout(conflict, options.IsNdjsonMode);
        else
            App.ErrorConsole.StructuredError(conflict);
        return CliNodeRunner.ExitAuthorizationRequired;
    }

    private static int ReportOptionError(CommandLineOptions options, string message) {
        Cli.TerminalHelper.Init();
        var catalogError = Cli.Output.CliErrorCatalog.ArgParseError(message);
        if (options.IsStructuredOutputMode)
            WriteStructuredErrorToStdout(catalogError, options.IsNdjsonMode);
        else
            App.ErrorConsole.StructuredError(catalogError);
        return (int)ExitCode.ArgumentParseError;
    }

    private static int HandleTimeoutException(TimeoutException ex, MainRunContext ctx) {
        Cli.TerminalHelper.Init();
        if (ctx.Options?.IsStructuredOutputMode == true)
            WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.NetTimeout(ex.Message), ctx.Options.IsNdjsonMode);
        else
            App.ErrorConsole.Warning($"请求超时: {ex.Message}");
        return (int)ExitCode.LlmCallTimeout;
    }

    private static int HandleConfigurationException(ConfigurationException ex, MainRunContext ctx) {
        Cli.TerminalHelper.Init();
        var hint = string.IsNullOrEmpty(ex.ConfigurationFilePath)
            ? "请检查配置文件或环境变量后重试"
            : $"配置文件: {ex.ConfigurationFilePath}；请检查后重试";
        var error = Cli.Output.CliErrorCatalog.ConfigInvalid(ex.Message, hint);
        if (ctx.Options?.IsStructuredOutputMode == true)
            WriteStructuredErrorToStdout(error, ctx.Options.IsNdjsonMode);
        else
            App.ErrorConsole.StructuredError(error);
        return (int)ExitCode.ConfigurationError;
    }

    private static int HandleUriFormatException(UriFormatException ex, MainRunContext ctx) {
        Cli.TerminalHelper.Init();
        var error = Cli.Output.CliErrorCatalog.ConfigInvalidValue(
            "endpoint", ex.Message,
            "请检查 JCC_ENDPOINT 环境变量或配置文件中的端点格式（如 http://localhost:8091/v1）");
        if (ctx.Options?.IsStructuredOutputMode == true)
            WriteStructuredErrorToStdout(error, ctx.Options.IsNdjsonMode);
        else
            App.ErrorConsole.StructuredError(error);
        return (int)ExitCode.ConfigurationError;
    }

    private static int HandleUnsupportedSchemeException(NotSupportedException ex, MainRunContext ctx) {
        Cli.TerminalHelper.Init();
        var error = Cli.Output.CliErrorCatalog.ConfigInvalidValue(
            "endpoint", ex.Message,
            "请检查 JCC_ENDPOINT 环境变量或配置文件中的端点格式（仅支持 http/https）");
        if (ctx.Options?.IsStructuredOutputMode == true)
            WriteStructuredErrorToStdout(error, ctx.Options.IsNdjsonMode);
        else
            App.ErrorConsole.StructuredError(error);
        return (int)ExitCode.ConfigurationError;
    }

    private static async Task<int> HandleGeneralExceptionAsync(Exception ex, MainRunContext ctx) {
        Diag.WriteLine($"[MAIN] 未捕获异常: {ex.GetType().FullName}: {ex.Message}");
        Diag.WriteLine($"[MAIN] StackTrace:\n{ex.StackTrace}");
        if (ex.InnerException is not null)
            Diag.WriteLine($"[MAIN] InnerException: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}\n{ex.InnerException.StackTrace}");
        var errorLog = await WriteErrorLogAsync(ex, logger: ctx.Logger).ConfigureAwait(false);
        Cli.TerminalHelper.Init();
        if (ctx.Options?.IsStructuredOutputMode == true) {
            WriteStructuredErrorToStdout(new Cli.Output.CliStructuredError(
                "RUNTIME_ERROR", ex.Message,
                hint: $"详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}",
                retryable: false), ctx.Options.IsNdjsonMode);
        } else {
            App.ErrorConsole.Fatal(ex.Message);
            Cli.TerminalHelper.WriteError($"  详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}");
        }
        return (int)ExitCode.GeneralError;
    }

    private static async Task UnregisterHubAgentAsync() {
        // ADR 0155: Agent 注销 — 进程退出时通知 Hub 服务端
        if (_hubAgentId is not { } hubAgentId || hubAgentId.IsEmpty) return;
        try {
            await EngineApplicationBuilder.UnregisterAgentAsync("http://localhost:3457", hubAgentId).ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[HUB] Agent 注销失败: {ex.Message}");
        }
    }

    private static AgentId? _hubAgentId;

    /// <summary>
    /// ADR 0069 的 jcc doctor 入口映射 — 仅在首个位置参数是 doctor 且不带帮助标志时生效。
    /// <para>复用 slash_call 直调链，不新增第二套斜杠命令执行器。</para>
    /// </summary>
    internal static string[]? RewriteDoctorAlias(string[] args, bool hasHelp) {
        if (hasHelp || args.Length == 0 || (args[0] != "doctor" && args[0] != "/doctor")) return null;
        var rewritten = new string[args.Length + 1];
        rewritten[0] = "slash_call";
        rewritten[1] = "doctor";
        Array.Copy(args, 1, rewritten, 2, args.Length - 1);
        return rewritten;
    }

    /// <summary>
    /// 执行子命令 — 先给「输出格式被忽略」的提示，再路由到节点。
    /// <para>抽成方法只为满足分析器的嵌套深度上限；行为与内联分支一致。</para>
    /// </summary>
    private static async Task<int> ExecuteSubCommandAsync(string[] args, int subCommandIndex) {
        // 固定输出格式的命令会把 --json/--format 静默丢掉：先提示，再照常执行（退出码不变）。
        if (FixedOutputContract.DescribeIgnoredMode(args[subCommandIndex], args[..subCommandIndex]) is { } ignoredOutputMode)
            App.ErrorConsole.Warning(ignoredOutputMode);
        return await App.Builder.ApplicationBuilder.RunSubCommandAsync(
            ReorderSubCommandToFront(args, subCommandIndex)).ConfigureAwait(false);
    }

    /// <summary>
    /// 将首个位置参数的子命令移到 args[0]。共享参数解析器接收前置全局选项；
    /// 卫星工具（rg/gh）只接收其认识的输出选项；tool 的本地动作仍保持原来的参数形状。
    /// 原始命令行仍供主进程的超时/profile/权限闸读取，绝不把 --trust 误传给外部搜索器。
    /// </summary>
    internal static string[] ReorderSubCommandToFront(string[] args, int subCmdIndex) {
        if (subCmdIndex == 0)
            return args;
        var command = args[subCmdIndex];
        var tail = args[(subCmdIndex + 1)..];
        var prefix = args[..subCmdIndex];
        var wantsHelp = prefix.Any(static token => token is "-h" or "--help");
        if (command == "tool")
            return wantsHelp ? [command, "--help", .. tail] : [command, .. tail];

        if (command is "rg" or "gh") {
            var outputOptions = new List<string>();
            if (wantsHelp)
                outputOptions.Add("--help");
            for (var i = 0; i < prefix.Length; i++) {
                if (prefix[i] == "--json")
                    outputOptions.Add(prefix[i]);
                else if (prefix[i] == "--format" && i + 1 < prefix.Length) {
                    outputOptions.Add(prefix[i]);
                    outputOptions.Add(prefix[++i]);
                }
            }
            return [command, .. outputOptions, .. tail];
        }

        return [command, .. prefix, .. tail];
    }

    /// <summary>
    /// 从 args 中提取 -h/--help 后的 topic 参数（支持多级，如 "scenario desktop"） — 用于多级渐进式展开帮助
    /// </summary>
    /// <summary>解析 --help-format 的值；非 text 格式受 JccProtocol + JccProtocolHelp 开关保护。</summary>
    private static bool TryGetHelpFormat(string[] args, out HelpFormat format) {
        format = HelpFormat.Text;
        for (var i = 0; i < args.Length - 1; i++) {
            if (args[i] != "--help-format") continue;
            if (!ProtocolHelpRenderer.TryParseFormat(args[i + 1], out format)) {
                App.ErrorConsole.StructuredError(CliErrorCatalog.ArgParseError("--help-format 取值必须是 text/markdown/man: " + args[i + 1]));
                return false;
            }
            if (format != HelpFormat.Text && (!JccFeatureFlags.JccProtocolEnabled || !JccFeatureFlags.JccProtocolHelpEnabled)) {
                App.ErrorConsole.StructuredError(CliErrorCatalog.ArgParseError("--help-format 非 text 格式需要启用统一协议帮助（JCC_UNIFIED_PROTOCOL_HELP）"));
                return false;
            }
            return true;
        }
        return true;
    }

    private static string? GetHelpTopic(string[] args) {
        for (var i = 0; i < args.Length - 1; i++) {
            if (args[i] is "-h" or "--help") {
                var parts = new List<string>();
                for (var j = i + 1; j < args.Length; j++) {
                    if (args[j].StartsWith('-')) break;
                    parts.Add(args[j]);
                }
                return parts.Count > 0 ? string.Join(' ', parts) : null;
            }
        }
        return null;
    }

    /// <summary>
    /// 区分「没写 -p/-r」与「写了但值为空」：后者会被解析成未提供，随后落入交互模式。
    /// 只检查紧邻的 token，避免把其他选项的字符串值（如 --system-prompt "-p"）误判成选项。
    /// </summary>
    private static string? DetectExplicitEmptyValue(string[] args, CommandLineOptions options) {
        if (HasEmptyValueFor(args, "-p", "--prompt") && string.IsNullOrWhiteSpace(options.Prompt))
            return "-p/--prompt 需要一个非空值：请写 jcc -p \"你的问题\"；只想进入界面请直接运行 jcc";
        if (HasEmptyValueFor(args, "-r", "--resume") && string.IsNullOrWhiteSpace(options.ResumeSessionId?.Value))
            return "-r/--resume 需要一个非空会话标识：用 /session list 查看可恢复会话";
        return null;
    }

    private static bool HasEmptyValueFor(string[] args, params string[] optionNames) {
        for (var i = 0; i < args.Length - 1; i++) {
            if (Array.IndexOf(optionNames, args[i]) >= 0 && string.IsNullOrWhiteSpace(args[i + 1]))
                return true;
        }
        return false;
    }


}

/// <summary>崩溃快照 JSON DTO — 供 JsonSerializer 序列化。</summary>
public sealed record CrashDumpSnapshotDto(
    Guid Id,
    DateTimeOffset CapturedAt,
    string FenceName,
    string Severity,
    string ExceptionType,
    string ExceptionMessage,
    string? ErrorCode,
    string? StackTrace,
    string Source,
    CrashDumpFrameDto[] ExceptionChain,
    CrashDumpContextDto ExecutionContext
);

/// <summary>异常链帧 DTO。</summary>
public sealed record CrashDumpFrameDto(int Depth, string ExceptionType, string Message, string? ErrorCode);

/// <summary>执行上下文 DTO。</summary>
public sealed record CrashDumpContextDto(string? OperationName, string? ToolName, int? TurnIndex, RequestId? RequestId, int ProcessId);