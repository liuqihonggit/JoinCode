namespace JoinCode.App.Builder;

/// <summary>
/// CLI 宿主命令工具 — 参数解析/帮助输出/版本/子命令路由（ADR 0143 宿主部分，引擎构建已拆至 EngineApplicationBuilder）
/// </summary>
public static class ApplicationBuilder {
    #region 基础设施方法 — 供 Main 直接调用

    /// <summary>
    /// 判断参数是否为子命令
    /// </summary>
    public static bool IsSubCommand(string arg) =>
        CliSubCommandExtensions.FromValue(arg) is not null;

    /// <summary>
    /// 执行子命令 — TASK100 S4：命令表面由节点表驱动，不再有 <c>if</c> / <c>switch</c> 分支树。
    /// <para>
    /// 流程：枚举值 → 节点（含别名）→ profile 门禁 → 节点执行。
    /// 未启用与未知是两种不同的错误：前者说明「这条命令存在但当前 profile 裁掉了」，
    /// 后者说明字面量本身就不存在 —— 混成一句会让裁剪变成难查的谜。
    /// </para>
    /// </summary>
    public static async Task<int> RunSubCommandAsync(string[] args) {
        // 时钟测试接缝（TASK164 §5.3）：仅当 JCC_TEST_CLOCK_* 设置时驱动一次回拨/前跳自检，
        // 未设置时是一次静态字段判空，零分配、零对象构造。
        await Infrastructure.Time.ClockSeam.SelfCheckAsync().ConfigureAwait(false);

        var subCommand = CliSubCommandExtensions.FromValue(args[0]);
        var node = subCommand is null ? null : CliCommandNodes.For(subCommand.Value);
        if (node is null)
            return CliCommandNodes.UnknownSubCommand(args);

        if (!CliCommandGate.IsEnabled(node.NodeId)) {
            TerminalHelper.WriteError(
                $"子命令 '{args[0]}' 未在当前 profile 启用（profile={CliCommandGate.ProfileName}，" +
                $"消费点={CliCommandNodes.ConsumerId}，节点={node.NodeId}）。");
            TerminalHelper.WriteError(
                $"  恢复用法: 在 resources/profiles/{CliCommandGate.ProfileName}.yaml 的 cli-commands 里加回 '- id: {node.NodeId}'。");
            return (int)ExitCode.ConfigurationError;
        }

        return await node.ExecuteAsync(args, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// 远程控制子命令（remote-control / rc / remote）— 从 <see cref="RunSubCommandAsync"/> 原样搬出，
    /// 由 <see cref="RemoteControlCliCommandNode"/> 调用；行为零改动。
    /// </summary>
    /// <param name="args">原始参数。</param>
    /// <returns>退出码。</returns>
    internal static async Task<int> ExecuteRemoteControlAsync(string[] args) {
        var bridgeFs = IO.FileSystem.FileSystemFactory.Create();
        var bridgeProcessService = new IO.ProcessService.PhysicalProcessService(
            new IO.ProcessService.ProcessStartInfoBuilder(new IO.ProcessService.ProcessEncodingProvider()));

        // 构建 Bridge Guard 服务容器 — 让生产环境真正启用 Guard 检查
        // 决策: 独立 DI 容器+手动注册最小服务集，避免引入完整 Host 初始化开销
        // 替代方案: 调用 AddJoinCodeCompositionAutoRegisteredServices（已否决，会注册大量无关服务）
        await using var bridgeServices = BuildBridgeGuardServices(bridgeFs);

        var command = new ChatCommands.Bridge.BridgeMainCommand(
            services: bridgeServices,
            fs: bridgeFs,
            processService: bridgeProcessService,
            policyService: bridgeServices.GetService<IRemotePolicyService>(),
            tokenStorage: bridgeServices.GetService<ITokenStorage>(),
            configService: bridgeServices.GetService<IConfigurationService>(),
            logger: bridgeServices.GetService<ILogger<ChatCommands.Bridge.BridgeMainCommand>>());
        var bridgeArgs = args.Length > 1 ? args[1..] : [];
        return await command.ExecuteAsync(bridgeArgs).ConfigureAwait(false);
    }

    /// <summary>
    /// schema 子命令 — 输出 CLI 参数定义 JSON（对齐架构指南可发现性：Schema 自省）。
    /// 由 <see cref="SchemaCliCommandNode"/> 调用；行为零改动。
    /// </summary>
    /// <returns>退出码 0。</returns>
    internal static int ExecuteSchemaCommand() {
        var props = CliArgSchema.Properties.Select(p => new Cli.Output.CliSchemaPropertyDto(
            p.Name, p.ShortName, p.Description, p.Type, p.AcceptsValue, p.RiskLevel, p.Category, p.Example)).ToArray();
        var result = new Cli.Output.CliSchemaResult(props);
        System.Console.WriteLine(Cli.Output.CliOutputEnvelope<Cli.Output.CliSchemaResult>.Success(result).ToJsonString());
        return 0;
    }

    /// <summary>
    /// 构建 Bridge Guard 服务容器 — 注册 BridgeMainCommand 所需的 Guard 服务及其依赖
    /// 决策: 手动注册最小服务集，避免引入完整 AddAiWorkflowServices 的初始化开销
    /// 替代方案: 调用 AddJoinCodeCompositionAutoRegisteredServices（已否决，会注册大量无关服务）
    /// </summary>
    /// <param name="fs">文件系统抽象（与 BridgeMainCommand 复用同一实例）</param>
    /// <returns>已注册 Guard 服务及依赖的 ServiceProvider（调用方负责 Dispose）</returns>
    internal static ServiceProvider BuildBridgeGuardServices(IFileSystem fs) {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace));
        services.AddSingleton(fs);

        // 最小容器依赖从清单按场景取（ADR 0180）：IConfigurationService / TelemetryConfig / ITelemetryService
        services.AddJccScenarioServices("bridge-minimal");

        // TokenStorage — 依赖 IFileSystem（已注册）
        // 用于加载 OAuth Token（未过期）
        services.AddSingleton<ITokenStorage, global::Services.OAuth.TokenStorage>();

        // RemotePolicyOptions — 从环境变量读取配置
        // 决策: 与 TelemetryConfig.FromEnvironment() 模式一致（环境变量优先）
        // 环境变量: JCC_REMOTE_POLICY_ENDPOINT / JCC_REMOTE_POLICY_KEY / JCC_REMOTE_POLICY_REFRESH_SECONDS / JCC_REMOTE_POLICY_CACHE_SECONDS
        var policyOptions = new Core.Policy.RemotePolicyOptions {
            ApiEndpoint = Environment.GetEnvironmentVariable(JccEnvVar.RemotePolicyEndpoint.ToValue()) ?? string.Empty,
            ClientKey = Environment.GetEnvironmentVariable(JccEnvVar.RemotePolicyKey.ToValue()) ?? string.Empty,
            RefreshInterval = ParseTimeSpanSeconds("JCC_REMOTE_POLICY_REFRESH_SECONDS", FeatureFlagCatalog.GetTimeSpan("ApplicationBuilder.DurationMs")),
            CacheExpiration = ParseTimeSpanSeconds("JCC_REMOTE_POLICY_CACHE_SECONDS", FeatureFlagCatalog.GetTimeSpan("ApplicationBuilder.Duration1Ms")),
        };
        services.AddSingleton(Options.Create(policyOptions));

        // TelemetryConfig / ITelemetryService 已由上面的 bridge-minimal 场景注册

        // IClockService — 支持环境变量 JCC_CLOCK_MODE=Fake 切换到 FakeClockService（调试/E2E测试）
        // 决策: 使用 ClockServiceFactory.Create() 而非直接注册 PhysicalClockService
        // 原因: 与 BuildBridgeGuardServices 中其他环境变量读取模式一致（TelemetryConfig/RemotePolicyOptions）
        // 替代方案已否决: services.AddSingleton<IClockService, PhysicalClockService>()（不支持环境变量切换）
        services.AddSingleton(ClockServiceFactory.Create());

        // 时钟测试接缝（TASK164 §5.3）：全仓 TimeProvider 的唯一 DI 注册点。
        // 未设置 JCC_TEST_CLOCK_* 时注册的是 TimeProvider.System，与显式注入系统时钟等价。
        services.AddSingleton(Infrastructure.Time.ClockSeam.Current);

        // HttpClient — 通过 IHttpClientFactory 管理（P1-3 已通过卫星项目 aot-httpclientfactory-test 验证 NativeAOT 兼容）
        // 决策: 使用 AddHttpClient<TClient, TImplementation>() 模式，DI 自动注入 HttpClient 到 RemotePolicyService
        // 优势: HttpMessageHandler 生命周期由 IHttpClientFactory 池化管理，避免 socket 耗尽
        // 替代方案已否决: services.AddSingleton<HttpClient>()（无 Handler 池化，长生命周期风险）
        services.AddHttpClient<IRemotePolicyService, Core.Policy.RemotePolicyService>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// 从环境变量解析 TimeSpan（秒数），失败返回默认值
    /// </summary>
    private static TimeSpan ParseTimeSpanSeconds(string envVar, TimeSpan defaultValue) {
        var value = Environment.GetEnvironmentVariable(envVar);
        if (int.TryParse(value, out var seconds) && seconds > 0)
            return TimeSpan.FromSeconds(seconds);
        return defaultValue;
    }

    /// <summary>
    /// 归一输出形状（TASK138）— SDK 客户端用 <c>--output-format stream-json</c>，本仓协议名是 ndjson，
    /// 两者同义（每行一个 JSON）；<c>--input-format stream-json</c> 且未显式指定输出格式时默认 ndjson
    /// （否则事件以人类可读文本写进 stdout，SDK 侧无法解析）。
    /// <para>优先级：显式输出格式 &gt; --json &gt; input-format 隐含 ndjson；与既有消费方
    /// （<c>IsJsonMode</c> 分支先于 <c>IsNdjsonMode</c>）保持一致。</para>
    /// </summary>
    /// <param name="json">--json 的值</param>
    /// <param name="outputFormat">--output-format 的值（SDK 方言，可空）</param>
    /// <param name="format">--format 的值（本仓方言，可空）</param>
    /// <param name="inputFormat">--input-format 的值（可空）</param>
    /// <returns>归一后的输出形状</returns>
    private static OutputMode ResolveOutputMode(bool json, string? outputFormat, string? format, string? inputFormat) {
        var effective = string.IsNullOrWhiteSpace(outputFormat) ? format : outputFormat;
        if (!string.IsNullOrWhiteSpace(effective)) {
            if (string.Equals(effective, "ndjson", StringComparison.OrdinalIgnoreCase)
                || string.Equals(effective, "stream-json", StringComparison.OrdinalIgnoreCase))
                return OutputMode.Ndjson;
            if (string.Equals(effective, "json", StringComparison.OrdinalIgnoreCase))
                return OutputMode.Json;
            return OutputMode.Text;
        }

        if (json)
            return OutputMode.Json;

        return string.Equals(inputFormat, "stream-json", StringComparison.OrdinalIgnoreCase)
            ? OutputMode.Ndjson
            : OutputMode.Text;
    }

    /// <summary>
    /// 解析命令行参数
    /// </summary>
    public static CommandLineOptions ParseArgs(string[] args) {
        var result = CliArgParser.Parse(args);
        if (result.HasError) {
            // HasError 为真时 Error 必有值，但 CliArgParser 的返回值没有 [NotNullWhen] 保证，
            // 因此显式给兜底文案而非用 ! 压制；走统一出口保证 --json/--format json 也返回结构化错误。
            global::JoinCode.Program.ReportArgParseError(args, result.Error ?? "命令行参数解析失败");
            Environment.Exit((int)ExitCode.ArgumentParseError);
        }

        // --debuglog: 尽早启用调试日志输出，确保后续所有 Diag.WriteLine 都能输出
        // 决策: 在构造 CommandLineOptions 之前调用，保证最早可能的诊断时机
        if (result.DebugLog)
            Abstractions.Utils.Diagnostics.Diag.EnableDebugLog();

        var options = BuildOptions(result);

        // --await N: 超时自动关闭秒数
        if (!string.IsNullOrWhiteSpace(result.Await) && int.TryParse(result.Await, out var awaitSeconds) && awaitSeconds > 0) {
            options = options with { AwaitTimeoutSeconds = awaitSeconds };
        }

        // 环境变量映射 — 由 CliOptionGenerator 从 [CliOption(EnvVar=...)] 声明自动生成
        // 别名展开（--yes→--no-confirm, --force/--bypass→--permission-mode bypass, --json→--format json）
        // 已在 CliArgParser.Parse 内部完成，此处只需同步环境变量
        CliArgParser.ApplyEnvVars(result);

        return FinalizeOptions(options);
    }

    private static CommandLineOptions BuildOptions(CliArgParseResult result) =>
        new() {
            ShowHelp = result.Help,
            ShowVersion = result.Version,
            PipeName = result.Pipe,
            Prompt = result.Prompt,
            PromptFile = result.PromptFile,
            Model = result.Model,
            Vendor = result.Vendor,
            NonInteractive = result.NonInteractive,
            NoConfirm = result.NoConfirm,
            TrustWorkspace = result.Trust,
            ForceInteractive = result.ForceInteractive,
            DebugLog = result.DebugLog,
            ContinueSession = result.Continue,
            ResumeSessionId = result.Resume is { } resume ? SessionId.From(resume) : null,
            PermissionMode = result.PermissionMode,
            DangerouslySkipPermissions = result.DangerouslySkipPermissions,
            Tools = new ToolFilter {
                Allowed = ParseToolList(result.AllowedTools),
                Denied = ParseToolList(result.DisallowedTools)
            },
            SystemPrompt = result.SystemPrompt,
            AppendSystemPrompt = result.AppendSystemPrompt,

            OutputMode = ResolveOutputMode(result.Json, result.OutputFormat, result.Format, result.InputFormat),
            InputFormat = result.InputFormat,
            ReplayUserMessages = result.ReplayUserMessages,
            DryRun = result.DryRun,
            Yes = result.Yes,
            Force = result.Force,
            Quiet = result.Quiet,
            IncludePartialMessages = result.IncludePartialMessages,
            JsonSchema = result.JsonSchema,
            Settings = result.Settings,
            DumpNodes = result.DumpNodes,
            DumpProfile = result.DumpProfile,
            Profile = result.Profile,
        };

    private static CommandLineOptions FinalizeOptions(CommandLineOptions options) {
        if (Cli.TerminalHelper.IsHeadless) {
            options = options with { NonInteractive = true };
        }

        if (options.ForceInteractive) {
            Cli.TerminalHelper.ForceInteractive = true;
            options = options with { NonInteractive = false };
        }

        // --no-confirm / --yes（别名已展开）→ ForceNonInteractive
        if (options.NoConfirm) {
            Core.Utils.TestEnvironmentDetector.ForceNonInteractive = true;
        }

        options = options with { DetectedHeadlessMode = Cli.TerminalHelper.IsHeadless ? HeadlessMode.NoTty : HeadlessMode.Interactive };

        if (options.NonInteractive && options.DetectedHeadlessMode == HeadlessMode.Interactive) {
            options = options with { DetectedHeadlessMode = HeadlessMode.UserRequested };
        }
        return options;
    }

    /// <summary>
    /// 解析工具列表（逗号或空格分隔）— 用于 --allowed-tools / --disallowed-tools
    /// 支持 "Read,Edit,Bash(git:*)" 和 "Read Edit Bash(git:*)" 两种格式
    /// </summary>
    private static List<string> ParseToolList(string? raw) {
        if (string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        // 逗号分隔优先，再尝试空格分隔
        var parts = raw.Contains(',')
            ? raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return parts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// 显示帮助信息 — 多级渐进式展开, 避免一次性注入过多帮助
    /// <para>jcc -h             → 分类概览(参数/子命令/环境变量/退出码)</para>
    /// <para>jcc -h options     → 参数选项详情(按分类分组)</para>
    /// <para>jcc -h sub         → 子命令分类概览</para>
    /// <para>jcc -h &lt;分类&gt;      → 该分类下的子命令列表</para>
    /// <para>jcc -h &lt;命令名&gt;    → 命令详情+示例</para>
    /// <para>jcc -h env         → 环境变量</para>
    /// <para>jcc -h exit        → 退出码</para>
    /// <para>jcc -h examples    → 使用示例</para>
    /// </summary>
    /// <returns>主题命中返回 true；未知主题（含仅给出拼写建议）返回 false，调用方据此设置退出码。</returns>
    public static bool ShowHelp(string? topic = null) => ShowHelp(topic, HelpFormat.Text);

    /// <summary>显示帮助（指定渲染格式）。</summary>
    public static bool ShowHelp(string? topic, HelpFormat format) {
        if (format == HelpFormat.Text) {
            Cli.TerminalHelper.WriteLine("JoinCode - AI 智能体命令行工具");
            Cli.TerminalHelper.NewLine();
        }

        if (string.IsNullOrWhiteSpace(topic)) {
            if (format == HelpFormat.Text) ShowHelpOverview();
            else Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderOverview(ProtocolRuntime.Model, format));
            return true;
        }

        var t = topic.Trim();
        var lower = t.ToLowerInvariant();

        // scenario 支持两级主题: scenario / scenario <name>
        if (lower is "scenario" or "scenarios" or "scene") {
            ShowScenarios();
            return true;
        }
        if (lower.StartsWith("scenario ", StringComparison.Ordinal)
            || lower.StartsWith("scenarios ", StringComparison.Ordinal)
            || lower.StartsWith("scene ", StringComparison.Ordinal)) {
            return ShowScenarioDetail(t.Substring(t.IndexOf(' ') + 1).Trim());
        }

        // 其他主题取第一个 word（兼容多参数输入如 "gh pr" → "gh"）
        var firstWord = t.Contains(' ') ? t.AsSpan(0, t.IndexOf(' ')).ToString() : t;
        return ShowFirstWordTopic(t, firstWord, format);
    }

    private static bool ShowFirstWordTopic(string t, string firstWord, HelpFormat format) {
        switch (firstWord.ToLowerInvariant()) {
            case "options" or "opt":
            if (format == HelpFormat.Text) {
                Cli.TerminalHelper.WriteLine(CliArgParser.GetHelpText("categorized").Replace("cliarg", "jcc"));
            } else {
                Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderOptions(ProtocolRuntime.Model, format, t.Length > firstWord.Length ? t[firstWord.Length..].Trim() : null));
            }
            break;
            case "sub" or "subcommand" or "subs":
            if (format == HelpFormat.Text) {
                Cli.TerminalHelper.WriteLine("子命令分类:");
                Cli.TerminalHelper.NewLine();
                // 帮助文本与节点表同源：profile 里删掉的命令不该继续出现在帮助里
                // （否则用户看到命令、点进去才被告知「未在当前 profile 启用」，那是两次浪费）。
                Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderSubCommands(
                    ProtocolRuntime.Model, null, JoinCode.CliCommands.CliCommandGate.IsEnabledLiteral, format));
            } else {
                Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderSubCommands(
                    ProtocolRuntime.Model, null, JoinCode.CliCommands.CliCommandGate.IsEnabledLiteral, format));
            }
            break;
            case "env" or "environment": {
                var envCategory = t.Length > firstWord.Length ? t[firstWord.Length..].Trim() : null;
                if (!ShowEnvironmentVariables(envCategory, format)) return false;
                break;
            }
            case "exit" or "exitcode" or "exitcodes":
            ShowExitCodes(format);
            break;
            case "config" or "configs" or "configuration":
            Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderConfig(ProtocolRuntime.Model, format));
            break;
            case "examples" or "ex" or "example":
            if (format == HelpFormat.Text) Cli.TerminalHelper.WriteLine(CliArgParser.GetHelpText("examples"));
            else Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderExamples(ProtocolRuntime.Model, format));
            break;
            default:
            // 先试整串：分类名可能自带空格（如「CLI 节点」），按第一个词截断会永远查不到。
            // 再试首词：兼容 `-h gh pr` 这种「命令 + 子参数」的写法。
            if (TryShowSlashCommandHelp(t)) break;
            if (TryShowSubCommandHelp(t, format)) break;
            if (TryShowSubCommandHelp(firstWord, format)) break;
            if (TryShowSubCommandSuggestion(t)) return false;
            if (TryShowSubCommandSuggestion(firstWord)) return false;
            Cli.TerminalHelper.WriteLine($"未知主题: {t}");
            Cli.TerminalHelper.NewLine();
            ShowHelpOverview();
            return false;
        }
        return true;
    }

    /// <summary>
    /// 帮助概览 — 第一级展开, 只显示分类入口
    /// </summary>
    private static void ShowHelpOverview() {
        Cli.TerminalHelper.WriteLine("用法: jcc [选项] [子命令] [参数]");
        Cli.TerminalHelper.NewLine();
        Cli.TerminalHelper.WriteLine("首次使用:");
        Cli.TerminalHelper.WriteLine("  jcc                      打开 TUI；先输入 /login 选择供应商并粘贴 API Key");
        Cli.TerminalHelper.WriteLine("  jcc -p \"解释这个项目\"     单次提问，不进入界面");
        Cli.TerminalHelper.NewLine();
        Cli.TerminalHelper.WriteLine("帮助主题:");
        Cli.TerminalHelper.WriteLine("  jcc -h scenario    情景模式(工具集+编排流程)");
        Cli.TerminalHelper.WriteLine("  jcc -h options     参数选项(按分类分组)");
        Cli.TerminalHelper.WriteLine("  jcc -h sub         子命令(按分类分组)");
        Cli.TerminalHelper.WriteLine("  jcc -h env         环境变量");
        Cli.TerminalHelper.WriteLine("  jcc -h exit        退出码");
        Cli.TerminalHelper.WriteLine("  jcc -h config      配置项与来源层级");
        Cli.TerminalHelper.WriteLine("  jcc -h examples    使用示例");
        Cli.TerminalHelper.NewLine();
        Cli.TerminalHelper.WriteLine("快捷方式:");
        Cli.TerminalHelper.WriteLine("  jcc -h <分类名>    直接查看子命令分类(如 jcc -h GitHub)");
        Cli.TerminalHelper.WriteLine("  jcc -h <命令名>    直接查看命令详情(如 jcc -h gh)");
    }

    /// <summary>
    /// 帮助主题疑似子命令拼写错误时给出相近命令 — `jcc -h schem` 不应直接落成未知主题。
    /// </summary>
    private static bool TryShowSubCommandSuggestion(string topic) {
        var name = topic.Trim();
        if (name.Length == 0) return false;

        var commands = Enum.GetValues<CliSubCommand>()
            .Select(static command => command.ToValue())
            .Where(static command => JoinCode.CliCommands.CliCommandGate.IsEnabledLiteral(command))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var suggestions = LlmJsonHelper.SuggestToolNames(name, commands);
        if (suggestions.Count == 0) return false;

        Cli.TerminalHelper.WriteLine($"未知主题: {name}。是否想用: {string.Join(", ", suggestions)}?（用 jcc -h <命令名> 查看）");
        return true;
    }

    /// <summary>
    /// 帮助主题命中斜杠命令时给出正确入口 — `jcc -h doctor` 不应落成“未知主题”。
    /// </summary>
    private static bool TryShowSlashCommandHelp(string topic) {
        var name = JoinCode.Abstractions.Tools.CliArgNormalizer.NormalizeNodeName(topic);
        if (name.Length == 0) return false;

        var catalog = new JoinCode.ChatCommands.GeneratedSlashCommandCatalog();
        var match = catalog.ByCategory.Values
            .SelectMany(static list => list)
            .FirstOrDefault(entry => string.Equals(entry.Name.TrimStart('/'), name, StringComparison.OrdinalIgnoreCase)
                || entry.Aliases.Any(alias => string.Equals(alias.TrimStart('/'), name, StringComparison.OrdinalIgnoreCase)));
        if (match is null) return false;

        Cli.TerminalHelper.WriteLine($"{match.Name} 是斜杠命令：{match.Description}");
        var directEntry = string.Equals(name, "doctor", StringComparison.OrdinalIgnoreCase)
            ? "非交互直接运行: jcc doctor；" : string.Empty;
        Cli.TerminalHelper.WriteLine($"{directEntry}在 jcc 交互界面输入 {match.Name}；查看参数: jcc slash_schema {match.Name}");
        return true;
    }

    /// <summary>
    /// 尝试显示子命令帮助 — 按分类名或命令名查找
    /// </summary>
    private static bool TryShowSubCommandHelp(string topic, HelpFormat format = HelpFormat.Text) {
        var help = ProtocolHelpRenderer.RenderSubCommands(
            ProtocolRuntime.Model, topic, JoinCode.CliCommands.CliCommandGate.IsEnabledLiteral, format);
        if (format == HelpFormat.Text && (help.StartsWith("未知命令", StringComparison.Ordinal)
            || help.StartsWith("未知分类", StringComparison.Ordinal)
            || help.StartsWith("命令 '", StringComparison.Ordinal))) return false;
        if (format != HelpFormat.Text && !ProtocolHelpRenderer.SubCommandEntries(ProtocolRuntime.Model)
                .Any(e => string.Equals(e.Name, topic, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(e.Category, topic, StringComparison.OrdinalIgnoreCase)))
            return false;
        Cli.TerminalHelper.WriteLine(help);
        return true;
    }

    /// <summary>
    /// 显示环境变量 — 从协议模型的 envVars 投影（JccEnvVar 枚举与帮助同源）。
    /// </summary>
    /// <param name="category">可选分类名；为空时列分类总览。</param>
    /// <param name="format">帮助渲染格式。</param>
    /// <returns>分类存在（或未指定分类）返回 true；未知分类返回 false，让 `-h env 未知` 以非 0 退出。</returns>
    private static bool ShowEnvironmentVariables(string? category = null, HelpFormat format = HelpFormat.Text) {
        var hint = "用 jcc -h env <分类> 查看该分类的环境变量";
        if (!string.IsNullOrWhiteSpace(category)) {
            var text = ProtocolHelpRenderer.RenderEnvVars(ProtocolRuntime.Model, category, hint, format);
            Cli.TerminalHelper.WriteLine(text);
            if (format == HelpFormat.Text)
                return !text.StartsWith("未知分类", StringComparison.Ordinal);
            return ProtocolRuntime.Model.EnvVars.Any(e => string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase));
        }
        if (format == HelpFormat.Text) {
            Cli.TerminalHelper.WriteLine("环境变量:");
            Cli.TerminalHelper.NewLine();
        }
        Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderEnvVars(ProtocolRuntime.Model, null, hint, format));
        return true;
    }

    /// <summary>
    /// 显示退出码 — 从协议模型的 exitCodes 投影（JccExitCode 枚举与帮助同源）。
    /// </summary>
    private static void ShowExitCodes(HelpFormat format = HelpFormat.Text) {
        Cli.TerminalHelper.WriteLine(ProtocolHelpRenderer.RenderExitCodes(
            ProtocolRuntime.Model, "退出码",
            "退出码用于脚本判断：0=成功，非 0 按上方含义处理；"
                + "上表为 Windows/.NET 完整值，bash/sh 等 POSIX shell 只保留低 8 位（如 1234→210、1240→216）", format));
    }

    /// <summary>
    /// 显示所有情景模式 — jcc -h scenario
    /// </summary>
    private static void ShowScenarios() {
        Cli.TerminalHelper.WriteLine("情景模式:");
        Cli.TerminalHelper.NewLine();
        if (ScenarioRegistry.Scenarios.Length == 0) {
            Cli.TerminalHelper.WriteLine("  (暂无已注册的情景模式)");
            return;
        }
        foreach (var s in ScenarioRegistry.Scenarios) {
            Cli.TerminalHelper.WriteLine($"  {s.Name}");
            Cli.TerminalHelper.WriteLine($"    {s.Description}");
            Cli.TerminalHelper.NewLine();
        }
        Cli.TerminalHelper.WriteLine("查看详情: jcc -h scenario <名称>");
    }

    /// <summary>
    /// 显示特定情景模式详情 — jcc -h scenario &lt;name&gt;，经 ToolMenuRenderer 统一渲染
    /// </summary>
    /// <param name="name">情景模式名。</param>
    /// <returns>名称存在返回 true；未知名称返回 false，让 `-h scenario 未知` 以非 0 退出。</returns>
    private static bool ShowScenarioDetail(string name) {
        var scenario = ScenarioRegistry.Find(name);
        if (scenario is null) {
            Cli.TerminalHelper.WriteLine($"未知情景模式: {name}");
            Cli.TerminalHelper.NewLine();
            ShowScenarios();
            return false;
        }
        Cli.TerminalHelper.WriteLine(ToolMenuRenderer.ToText(scenario).TrimEnd());
        return true;
    }

    /// <summary>
    /// 显示版本 — <paramref name="json"/> 为 <see langword="true"/> 时输出结构化信封。
    /// <para>`jcc --version --json` 曾被静默降级成人类文本；脚本要判断版本只能正则抓字符串。</para>
    /// </summary>
    /// <param name="json">是否输出结构化 JSON（<c>--json</c> / <c>--format json</c>）。</param>
    public static void ShowVersion(bool json = false) {
        var assemblyVersion = typeof(ApplicationBuilder).Assembly.GetName().Version;
        var appVersion = assemblyVersion?.ToString() ?? "1.0.0";
        var runtimeVersion = Environment.Version.ToString();
        if (json) {
            Cli.TerminalHelper.WriteLine(Cli.Output.CliOutputEnvelope<Cli.Output.CliVersionResult>
                .Success(new Cli.Output.CliVersionResult(appVersion, runtimeVersion)).ToJsonString());
            return;
        }
        Cli.TerminalHelper.WriteLine($"JoinCode v{appVersion}");
        Cli.TerminalHelper.WriteLine($"运行时: .NET {runtimeVersion}");
    }

    #endregion
}