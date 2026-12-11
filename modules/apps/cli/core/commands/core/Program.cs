namespace JoinCode;

/// <summary>
/// 程序入口点 — 显式声明应用启动流程
/// </summary>
partial class Program {
    static async Task<int> Main(string[] args) {
        var swTotal = PerfTimer.Start("Program.Main 总耗时");
        args = RestoreMsysPathExpansion(args);

        // 真机验收入口 — 直接复用 TUI 宿主的非交互探针，不经过参数解析/引擎双组装
        if (args is ["--selftest-tui"])
            return await NativeTui.Host.Program.RunSelftestAsync().ConfigureAwait(false);
        if (args is ["--selftest-tui-turn"])
            return await NativeTui.Host.Program.RunSelftestTurnAsync().ConfigureAwait(false);
        if (args is ["--selftest-tui-commands"])
            return await NativeTui.Host.Program.RunSelftestCommandsAsync().ConfigureAwait(false);
        if (args is ["--selftest-input"])
            return await NativeTui.Host.Program.RunSelftestInputAsync().ConfigureAwait(false);
        if (args is ["--probe-terminal-input"])
            return await NativeTui.Host.Program.RunTerminalInputProbeAsync().ConfigureAwait(false);
        if (args is ["--selftest-crossproc"])
            return await CrossProcessSelftest.RunParentAsync().ConfigureAwait(false);
        if (args.Length == 6 && args[0] == "--selftest-crossproc" && args[1] == "worker")
            return await CrossProcessSelftest.RunWorkerAsync(args[2], args[3], args[4], args[5]).ConfigureAwait(false);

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
        if (secretWarning is not null) {
            Cli.TerminalHelper.Init();
            App.ErrorConsole.StructuredError(Cli.Output.CliErrorCatalog.ArgParseError(secretWarning));
            return (int)ExitCode.ArgumentParseError;
        }

        InstallGlobalExceptionHandlers();
        using var globalJob = CreateGlobalJobObject();

        // --await N: 全局超时计时器 — 在子命令路由之前启动，确保所有路径（mcp_call/slash_call 等）都有超时保护
        // --await 值验证 — 无效值(非数字/零/负数)直接报错,避免静默降级导致无超时保护(BUG#4)
        var awaitError = ValidateAwaitArg(args);
        if (awaitError is not null) {
            Cli.TerminalHelper.Init();
            if (IsStructuredOutputFromArgs(args))
                WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.ArgParseError(awaitError), IsNdjsonFromArgs(args));
            else
                App.ErrorConsole.StructuredError(Cli.Output.CliErrorCatalog.ArgParseError(awaitError));
            return (int)ExitCode.ArgumentParseError;
        }

        // --permission-mode / --format 值验证 — 无效值直接报错,避免静默接受(BUG#5/BUG#6)
        var enumError = ValidateEnumArgs(args);
        if (enumError is not null) {
            Cli.TerminalHelper.Init();
            if (IsStructuredOutputFromArgs(args))
                WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.ArgParseError(enumError), IsNdjsonFromArgs(args));
            else
                App.ErrorConsole.StructuredError(Cli.Output.CliErrorCatalog.ArgParseError(enumError));
            return (int)ExitCode.ArgumentParseError;
        }

        // --quiet / -q: 静默模式 — 抑制 Warning 和 Info 输出(BUG#3)
        var isQuiet = Array.IndexOf(args, JccCliArgEnumConstants.Quiet) >= 0 || Array.IndexOf(args, "-q") >= 0;
        App.ErrorConsole.IsQuiet = isQuiet;
        if (isQuiet)
            Environment.SetEnvironmentVariable("JCC_LOG_LEVEL", "Error");
        await using var earlyAwaitTimer = StartEarlyAwaitTimer(args);

        Cli.TerminalHelper.Init();
        JoinCode.Abstractions.Shell.CommandTerminal.SetConsole(new CliCommandConsole());
        ILogger<Program>? logger = null;
        CommandLineOptions? options = null;
        try {
            // 1. 本地化 — 自动检测电脑配置语言（JCC_LANGUAGE可覆盖）
            Infrastructure.Localization.LocalizerInitializer.Initialize(
                JoinCode.Abstractions.Utils.LocalLanguageDetector.Detect());

            // 2. 帮助优先 — -h/--help 在 args 中时跳过子命令路由, 直接进入帮助系统
            var hasHelp = Array.IndexOf(args, "-h") >= 0 || Array.IndexOf(args, "--help") >= 0;

            // 3. 子命令只识别第一个真正的位置参数；-p/--model 等选项值绝不能被当成命令。
            //    --help 时标记了 [SubCommandInfo(SelfHelp = true)] 的子命令自行处理，其余走全局帮助。
            var subCmdIndex = CliCommands.FlatSubCommandRouter.FindSubCommandIndex(args);
            if (subCmdIndex is int idx) {
                if (!hasHelp || CliSubCommandHelpText.SelfHelpCommands.Contains(args[idx]))
                    return await ExecuteSubCommandAsync(args, idx).ConfigureAwait(false);

                // 非 SelfHelp 子命令的 --help（如 `jcc mcp_call --help`）应展示该命令自己的用法，
                // 不能落到全局概览——那等于让用户再猜一次命令名。
                return App.Builder.ApplicationBuilder.ShowHelp(args[idx]) ? 0 : 3;
            }

            // 4. 参数解析 → CommandLineOptions（后续全部使用 options，不再传递原始 args）
            // TASK100: --dump-nodes 是纯诊断命令，先于参数解析处理 —— --json / --verify 是它私有的
            // 修饰符，不进入全局选项表（否则会被判为未知选项而无法用于 CI 门禁）。
            if (Array.IndexOf(args, "--dump-nodes") >= 0) return DumpNodesInfo(
                json: Array.IndexOf(args, "--json") >= 0,
                verify: Array.IndexOf(args, "--verify") >= 0);

            var swParse = PerfTimer.Start("ParseArgs");
            options = App.Builder.ApplicationBuilder.ParseArgs(args);
            swParse?.Stop();
            if (options.ShowHelp) {
                var helpTopic = GetHelpTopic(args);
                // `jcc bridge --help`：-h 在末尾，topic 为空，但前面那个裸位置参数是拼错的命令。
                // 直接回落到总览会把它藏起来（还 exit 0），与 `jcc bridge` 的 exit 3 自相矛盾；
                // 这里改走未知主题路径，给出诊断再退出 3。
                if (helpTopic is null && CliCommands.FlatSubCommandRouter.FindUnexpectedPositional(args) is { } unknownToken)
                    helpTopic = unknownToken;
                return App.Builder.ApplicationBuilder.ShowHelp(helpTopic) ? 0 : 3;
            }
            if (options.ShowVersion) { App.Builder.ApplicationBuilder.ShowVersion(options.IsStructuredOutputMode); return 0; }

            // --dump-profile: 诊断命令 — 输出后直接退出
            if (options.DumpProfile is not null) return DumpProfileInfo(options.DumpProfile);

            // 4a. 显式空值 — `-p ""` 会让 IsNonInteractiveMode 为 false 并进入全屏交互，
            // 无 TTY 时无限等待（真机曾把执行端卡死）。空提示词/空会话标识在启动前直接失败。
            var emptyValueError = DetectExplicitEmptyValue(args, options);
            if (emptyValueError is not null) {
                Cli.TerminalHelper.Init();
                if (options.IsStructuredOutputMode)
                    WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.ArgParseError(emptyValueError), options.IsNdjsonMode);
                else
                    App.ErrorConsole.StructuredError(Cli.Output.CliErrorCatalog.ArgParseError(emptyValueError));
                return (int)ExitCode.ArgumentParseError;
            }

            // 4b. 解析成功后仍有裸位置参数 = 没有任何合法语义（子命令已在上面路由）。
            // 静默忽略会让人以为参数生效，实际进入 TUI 或丢掉附加内容 —— 明确报错。
            var unexpectedPositional = CliCommands.FlatSubCommandRouter.FindUnexpectedPositional(args);
            if (unexpectedPositional is not null) {
                var message = $"未识别的参数: {unexpectedPositional}（子命令或提示词请放在对应位置，如 jcc -p \"问题\"；斜杠命令（如 /doctor）需在 jcc 交互界面内输入；用 jcc --help 查看用法）";
                Cli.TerminalHelper.Init();
                if (options.IsStructuredOutputMode)
                    WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.ArgParseError(message), options.IsNdjsonMode);
                else
                    App.ErrorConsole.StructuredError(Cli.Output.CliErrorCatalog.ArgParseError(message));
                return (int)ExitCode.ArgumentParseError;
            }

            // 阶段 3 launcher：agent shell 里启动新的 jcc 会话会自建全量权限 broker，
            // 绕过父 agent 的工具域。子命令（tool/mcp_call/slash_call/gh…）在路由层已返回，
            // 这里只剩 TUI / -p 两种启动形态，默认拒绝；JCC_ALLOW_NESTED_LAUNCH=1 可显式放开。
            var authorizationPipe = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.PipeVariable);
            var nestedLaunchOverride = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.AllowNestedLaunchVariable);
            if (!string.IsNullOrWhiteSpace(authorizationPipe) && string.IsNullOrWhiteSpace(nestedLaunchOverride)) {
                const string reason = "当前 agent shell 不允许启动新的 jcc 会话（新进程不受父 broker 的工具域约束）";
                const string next = "改用 jcc tool call / jcc mcp_call / jcc slash_call，或交由具备对应职责的代理执行";
                if (options.IsStructuredOutputMode)
                    WriteStructuredErrorToStdout(CliErrorCatalog.ConflictPermissionDenied($"{reason}；{next}"), options.IsNdjsonMode);
                else
                    App.ErrorConsole.StructuredError(CliErrorCatalog.ConflictPermissionDenied($"{reason}；{next}"));
                return CliNodeRunner.ExitAuthorizationRequired;
            }


            // 早期超时计时器已完成使命（子命令路由已过），主路径计时器接管 — 避免双重超时输出
            earlyAwaitTimer?.Dispose();
            await using var awaitTimer = StartAwaitTimer(options, options.IsStructuredOutputMode, logger);

            var fs = IO.FileSystem.FileSystemFactory.Create();

            // ADR 0155: AgentHubServer — 多 Agent 中央服务器，随首个 jcc 自动拉起独立进程
            // 检测端口 3457 是否有服务在运行，没有则 Process.Start 拉起 jcchub.exe
            var swHub = PerfTimer.Start("EnsureHubServerAsync");
            await HubLaunchCoordinator.EnsureHubServerAsync(options, fs).ConfigureAwait(false);
            swHub?.Stop();

            // ADR 0155: 注册当前 jcc 实例到 Hub 服务端，启动心跳+消息接收
            var swHubReg = PerfTimer.Start("RegisterHubAgentAsync");
            await using var hubAgent = await HubLaunchCoordinator.RegisterHubAgentAsync(options, fs).ConfigureAwait(false);
            swHubReg?.Stop();

            // ADR 0149: 默认(非非交互)→ TUI, 非交互(-p)→ NonInteractiveModeRunner
            // TUI 分支: NativeTui.Host 自己组装引擎(EngineSession.CreateAsync),跳过 CreateCliSessionAsync 避免重复组装
            if (!options.IsNonInteractiveMode) {
                return await NativeTui.Host.Program.RunInteractiveAsync().ConfigureAwait(false);
            }

            var swSession = PerfTimer.Start("CreateCliSessionAsync");
            var engineResult = await App.Builder.CliSessionFactory.CreateCliSessionAsync(options, fs).ConfigureAwait(false);
            swSession?.Stop();

            var config = engineResult.Config;
            _hubAgentId = config.Provider.AgentId;
            await using var host = engineResult.Host;

            logger = host.Services.GetService<ILogger<Program>>();

            int exitCode;
            var swRun = PerfTimer.Start("NonInteractiveModeRunner.RunAsync");
            exitCode = await Entry.NonInteractiveModeRunner.RunAsync(config, options, host).ConfigureAwait(false);
            swRun?.Stop();

            // TASK159 — 退出前排空回合钩子投递的后台工作（dream 自动整合）。
            // 放在 RunAsync 之外而不是里面：内部有 stream-json 的早退分支，只包一处才不会漏。
            var swDrain = PerfTimer.Start("DrainBackgroundWorkAsync");
            await Entry.NonInteractiveModeRunner.DrainBackgroundWorkAsync(host.Services).ConfigureAwait(false);
            swDrain?.Stop();

            swTotal?.Stop();
            return exitCode;
        } catch (OperationCanceledException) {
            // P2-7: 用户取消（Ctrl+C）或网络请求取消 — 静默退出，不写 error.log（非程序 bug）
            // 退出码 130 = POSIX 标准（128 + SIGINT=2），便于 shell 脚本区分中断与正常错误
            return (int)ExitCode.Interrupted;
        } catch (TimeoutException ex) {
            // 超时兜底 — NonInteractiveExecuteStep 已先捕获，此处处理管道其他步骤的超时
            Cli.TerminalHelper.Init();
            if (options?.IsStructuredOutputMode == true) {
                WriteStructuredErrorToStdout(Cli.Output.CliErrorCatalog.NetTimeout(ex.Message), options.IsNdjsonMode);
            } else {
                App.ErrorConsole.Warning($"请求超时: {ex.Message}");
            }
            return (int)ExitCode.LlmCallTimeout;
        } catch (ConfigurationException ex) {
            // P2-7: 配置问题 — 友好提示，不写入 error.log（非程序 bug，用户可自行修复）
            // 退出码 2 = 配置错误专用，便于 CI/脚本区分配置问题与运行时错误
            Cli.TerminalHelper.Init();
            var hint = string.IsNullOrEmpty(ex.ConfigurationFilePath)
                ? "请检查配置文件或环境变量后重试"
                : $"配置文件: {ex.ConfigurationFilePath}；请检查后重试";
            var error = Cli.Output.CliErrorCatalog.ConfigInvalid(
                ex.Message,
                hint);
            if (options?.IsStructuredOutputMode == true) {
                WriteStructuredErrorToStdout(error, options.IsNdjsonMode);
            } else {
                App.ErrorConsole.StructuredError(error);
            }
            return (int)ExitCode.ConfigurationError;
        } catch (UriFormatException ex) {
            // 无效 endpoint URI 格式 — 配置错误，友好提示
            Cli.TerminalHelper.Init();
            var error = Cli.Output.CliErrorCatalog.ConfigInvalidValue(
                "endpoint",
                ex.Message,
                "请检查 JCC_ENDPOINT 环境变量或配置文件中的端点格式（如 http://localhost:8091/v1）");
            if (options?.IsStructuredOutputMode == true) {
                WriteStructuredErrorToStdout(error, options.IsNdjsonMode);
            } else {
                App.ErrorConsole.StructuredError(error);
            }
            return (int)ExitCode.ConfigurationError;
        } catch (NotSupportedException ex) when (ex.Message.Contains("scheme", StringComparison.OrdinalIgnoreCase)) {
            // 不支持的 URI scheme（如 ftp://）— 配置错误，友好提示
            Cli.TerminalHelper.Init();
            var error = Cli.Output.CliErrorCatalog.ConfigInvalidValue(
                "endpoint",
                ex.Message,
                "请检查 JCC_ENDPOINT 环境变量或配置文件中的端点格式（仅支持 http/https）");
            if (options?.IsStructuredOutputMode == true) {
                WriteStructuredErrorToStdout(error, options.IsNdjsonMode);
            } else {
                App.ErrorConsole.StructuredError(error);
            }
            return (int)ExitCode.ConfigurationError;
        } catch (Exception ex) when (ex is OutOfMemoryException or TypeInitializationException) {
            // P2-7: 不可恢复异常 — 记录日志后 rethrow 让进程崩溃（继续运行可能损坏数据）
            await WriteErrorLogAsync(ex, fatal: true, logger).ConfigureAwait(false);
            throw;
        } catch (Exception ex) {
            // 通用异常 — 记录日志并友好提示
            // 视角2 #27: 使用 ErrorConsole.Fatal 渲染（红色致命错误 + 图标）
            // 诊断: 完整异常信息写入 error.log 供调试，不直接打印堆栈给用户
            Diag.WriteLine($"[MAIN] 未捕获异常: {ex.GetType().FullName}: {ex.Message}");
            Diag.WriteLine($"[MAIN] StackTrace:\n{ex.StackTrace}");
            if (ex.InnerException is not null)
                Diag.WriteLine($"[MAIN] InnerException: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}\n{ex.InnerException.StackTrace}");

            var errorLog = await WriteErrorLogAsync(ex, logger: logger).ConfigureAwait(false);

            Cli.TerminalHelper.Init();
            if (options?.IsStructuredOutputMode == true) {
                WriteStructuredErrorToStdout(new Cli.Output.CliStructuredError(
                    "RUNTIME_ERROR", ex.Message,
                    hint: $"详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}",
                    retryable: false), options.IsNdjsonMode);
            } else {
                App.ErrorConsole.Fatal(ex.Message);
                Cli.TerminalHelper.WriteError($"  详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}");
            }

            return (int)ExitCode.GeneralError;
        } finally {
            // ADR 0155: Agent 注销 — 进程退出时通知 Hub 服务端
            if (!string.IsNullOrEmpty(_hubAgentId)) {
                try {
                    await EngineApplicationBuilder.UnregisterAgentAsync("http://localhost:3457", _hubAgentId).ConfigureAwait(false);
                } catch (Exception ex) {
                    Diag.WriteLine($"[HUB] Agent 注销失败: {ex.Message}");
                }
            }
        }
    }

    private static string? _hubAgentId;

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
        if (HasEmptyValueFor(args, "-r", "--resume") && string.IsNullOrWhiteSpace(options.ResumeSessionId))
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
public sealed record CrashDumpContextDto(string? OperationName, string? ToolName, int? TurnIndex, string? RequestId, int ProcessId);