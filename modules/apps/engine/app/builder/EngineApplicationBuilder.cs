namespace JoinCode.App.Builder;

/// <summary>
/// 引擎应用构建器 — 链式注册模块并构建 Host（ADR 0143 从 cli ApplicationBuilder 拆分的引擎部分）。
/// <para>宿主差异（终端日志/参数解析/帮助输出）留在宿主侧：CLI 宿主经 <see cref="EngineSessionFactory"/> 调用。</para>
/// <para>日志 provider 由宿主注入 — 引擎不感知终端（ConsoleActor 等 CLI 表现层由 CLI 宿主传入）。</para>
/// </summary>
public sealed class EngineApplicationBuilder {
    private readonly List<IAppModule> _modules = [];

    /// <summary>默认构造函数 — 初始化空模块列表</summary>
    public EngineApplicationBuilder() { }

    /// <summary>
    /// 注册模块（泛型版本）
    /// </summary>
    public EngineApplicationBuilder UseModule<TModule>() where TModule : IAppModule, new() {
        _modules.Add(new TModule());
        return this;
    }

    /// <summary>
    /// 注册模块（实例版本）— 供外部宿主（如 GUI/TUI）传入跨项目边界的模块
    /// </summary>
    public EngineApplicationBuilder UseModule(IAppModule module) {
        _modules.Add(module);
        return this;
    }

    /// <summary>
    /// 构建 Host — 按注册顺序调用各模块的 ConfigureServices（顺序由 resources/app/modules.yaml 声明）
    /// <para>loggerProvider 非空时替代默认 console 日志（ADR 0100：清除默认 AddConsole，由宿主注入表现层 provider）</para>
    /// </summary>
    public IHost BuildHost(WorkflowConfig config, CommandLineOptions options, ILoggerProvider? loggerProvider = null) {
        var context = new AppModuleContext {
            Options = options,
            Config = config
        };

        return Host.CreateDefaultBuilder()
            .ConfigureServices((_, services) => RegisterServices(services, config, options, context))
            .ConfigureLogging(logging => ConfigureLoggingProviders(logging, loggerProvider))
            .Build();
    }

    private void RegisterServices(IServiceCollection services, WorkflowConfig config, CommandLineOptions options, AppModuleContext context) {
        services.AddSingleton(config);
        // 视角1 #3: 注册 CommandLineOptions 为单例，供 PermissionConfig 后配置读取
        services.AddSingleton(options);

        // 时钟测试接缝（TASK164 §5.3）：引擎容器与 CLI 桥接容器共用 ClockSeam 这一个解析点。
        // 未设置 JCC_TEST_CLOCK_* 时注册的是 TimeProvider.System，与不注册等价；设置后
        // 引擎侧任何构造参数为 TimeProvider 的服务都会拿到测试时钟，而不是各自回退系统时钟。
        services.AddSingleton(Infrastructure.Time.ClockSeam.Current);

        // SkipChatServices=true 且未 SkipToolFilter 时默认只注册 gh_* 工具 — jcc gh 等元命令不需要 file/shell/search 等工具；
        // 但 mcp_call 要执行「任意一个」工具，由调用方经 ToolNameFilter 指定放行的工具名（只构造那一个 handler）。
        // mcp serve 需要暴露所有工具给外部客户端，设 SkipToolFilter=true 跳过过滤
        if (options.Skip.ChatServices && !options.Skip.ToolFilter) {
            if (options.ToolNameFilter is { } requested) {
                services.AddSingleton<Func<string, bool>>(name =>
                    name.StartsWith("gh_", StringComparison.OrdinalIgnoreCase) || requested(name));
            } else {
                services.AddSingleton<Func<string, bool>>(static name => name.StartsWith("gh_", StringComparison.OrdinalIgnoreCase));
            }
        }

        foreach (var module in _modules) {
            var sw = PerfTimer.Start($"  ConfigureServices {module.GetType().Name}");
            module.ConfigureServices(services, context);
            sw?.Stop();
        }

        // 视角1 #3: 后配置 PermissionConfig，合并 --allowed-tools / --disallowed-tools CLI 参数
        // 决策: 使用 IOptions 后配置模式，在 Guard 模块的默认配置之后追加，不破坏封装
        // 替代方案已否决: 修改 Guard 模块接口（破坏组件边界）
        services.AddOptions<NetworkRetryOptions>();
        services.AddOptions<PermissionConfig>()
            .Configure<CommandLineOptions>((permConfig, cliOptions) => {
                if (cliOptions.Tools.Allowed is { Count: > 0 }) {
                    foreach (var tool in cliOptions.Tools.Allowed) {
                        if (!permConfig.AutoApprovedTools.ContainsKey(tool)) {
                            permConfig.AutoApprovedTools = permConfig.AutoApprovedTools.Upsert(new ToolPermissionRule { ToolName = tool, Description = "From CLI --allowed-tools" });
                        }
                    }
                    Diag.WriteLine($"[MAIN] --allowed-tools 合并 {cliOptions.Tools.Allowed.Count} 个工具到 PermissionConfig.AutoApprovedTools");
                }

                if (cliOptions.Tools.Denied is { Count: > 0 }) {
                    foreach (var tool in cliOptions.Tools.Denied) {
                        if (!permConfig.AutoRejectedTools.ContainsKey(tool)) {
                            permConfig.AutoRejectedTools = permConfig.AutoRejectedTools.Upsert(new ToolPermissionRule { ToolName = tool, Description = "From CLI --disallowed-tools" });
                        }
                    }
                    Diag.WriteLine($"[MAIN] --disallowed-tools 合并 {cliOptions.Tools.Denied.Count} 个工具到 PermissionConfig.AutoRejectedTools");
                }
            });
    }

    private static void ConfigureLoggingProviders(ILoggingBuilder logging, ILoggerProvider? loggerProvider) {
        // ADR 0100: 清除 Host.CreateDefaultBuilder() 的默认 AddConsole，避免绕过宿主表现层
        logging.ClearProviders();
        if (loggerProvider is not null)
            logging.AddProvider(loggerProvider);
        else
            // Bug 13 修复：AddConsole 默认写 stdout，污染 JSON 输出。设 LogToStandardErrorThreshold=Trace 使全部日志走 stderr
            logging.AddConsole(consoleOptions => {
                consoleOptions.FormatterName = "simple";
                consoleOptions.LogToStandardErrorThreshold = LogLevel.Trace;
            });

        var minLevelStr = Environment.GetEnvironmentVariable(JccEnvVar.LogLevel.ToValue());
        var minLevel = minLevelStr switch {
            "Trace" => LogLevel.Trace,
            "Debug" => LogLevel.Debug,
            "Information" => LogLevel.Information,
            "Warning" => LogLevel.Warning,
            "Error" => LogLevel.Error,
            _ => LogLevel.Warning
        };
        logging.SetMinimumLevel(minLevel);
    }

    /// <summary>
    /// 模块初始化 — 按注册顺序调用各模块的 ConfigureAsync（顺序由 resources/app/modules.yaml 声明）
    /// </summary>
    public async Task ConfigureModulesAsync(IServiceProvider services) {
        foreach (var module in _modules) {
            // P2-5: 迁移到 Diag.WriteLine，统一受 JCC_DEBUGLOG 控制
            Diag.WriteLine($"[MODULE] {module.GetType().Name} start");
            var sw = PerfTimer.Start($"  模块 {module.GetType().Name}");
            await module.ConfigureAsync(services, CancellationToken.None).ConfigureAwait(false);
            sw?.Stop();
            Diag.WriteLine($"[MODULE] {module.GetType().Name} done");
        }
    }

    /// <summary>
    /// 加载配置 — Hub 优先，Hub 不可达时默认报错退出。
    /// 设置 JCC_ALLOW_DIRECT_FALLBACK=1 可允许回退到直接连接模式（E2E 测试用）。
    /// 显式端点（JCC_ENDPOINT 或 --settings 声明 endpoint）跳过 Hub，直接走直接连接模式。
    /// </summary>
    public static async Task<WorkflowConfig> LoadConfigAsync(CommandLineOptions options, IFileSystem fs, IModelConfigLoader? modelConfigLoader = null) {
        // 工具元命令（mcp_call/mcp_list/mcp_schema/mcp_serve）不碰 LLM：构 ProviderDefinitionRegistry + 读模型目录
        // 实测占单次调用 2.5s 里的 1.3s，且没有任何消费者读这份 Provider。
        if (options.Skip.ProviderConfig) {
            Diag.WriteLine("[CONFIG] 工具元命令 — 跳过供应商/模型配置加载");
            return await BuildToolCommandConfigAsync(fs).ConfigureAwait(false);
        }

        // 显式端点（JCC_ENDPOINT 或 --settings 声明了带 endpoint 的 profile）优先于 Hub：
        // 调用方已自行选定供应商，不得被 Hub 代理覆盖（TASK171 A-1）。
        var swExplicit = JoinCode.Abstractions.Utils.PerfTimer.Start("  LoadConfig.HasExplicitEndpoint");
        var explicitEndpoint = await HasExplicitEndpointAsync(options, fs).ConfigureAwait(false);
        swExplicit?.Stop();

        var swHubProbe = JoinCode.Abstractions.Utils.PerfTimer.Start("  LoadConfig.IsHubServerAvailable(HTTP)");
        var hubAvailable = !explicitEndpoint && await IsHubServerAvailableAsync().ConfigureAwait(false);
        swHubProbe?.Stop();

        if (hubAvailable) {
            Diag.WriteLine("[HUB] Hub 服务可用，使用 Hub 协议 — 跳过 Provider 配置加载");
            var hubConfig = await LoadHubConfigAsync(fs, options, modelConfigLoader).ConfigureAwait(false);

            if (options.IsPipeMode)
                hubConfig = hubConfig with { PipeEndpoint = new PipeTransportConfig { PipeName = options.PipeName ?? throw new InvalidOperationException("PipeName required in pipe mode") } };

            return hubConfig;
        }

        if (!explicitEndpoint && !IsDirectFallbackAllowed()) {
            throw new InvalidOperationException(
                "Hub 服务不可达（jcc 启动时应自动拉起 jcchub.exe 并监听 http://localhost:3457，自动拉起失败时请手动运行）。" +
                "如需在无 Hub 环境下运行（如 E2E 测试），设置环境变量 JCC_ALLOW_DIRECT_FALLBACK=1。");
        }

        Diag.WriteLine(explicitEndpoint
            ? "[HUB] 显式端点（JCC_ENDPOINT/--settings）— 跳过 Hub 探测，使用直接连接"
            : "[HUB] Hub 服务不可达 — 回退到直接连接模式（JCC_ALLOW_DIRECT_FALLBACK=1）");
        return await LoadDirectConfigAsync(options, fs, modelConfigLoader).ConfigureAwait(false);
    }

    /// <summary>
    /// 是否显式指定了供应商端点 — <c>JCC_ENDPOINT</c> 非空，或 <c>--settings</c> 来源声明了带 endpoint 的 profile。
    /// <para>显式端点表示调用方自行选定供应商，必须跳过 Hub 代理与自动拉起（否则端点/API Key 会被 Hub 覆盖）。</para>
    /// </summary>
    public static async Task<bool> HasExplicitEndpointAsync(CommandLineOptions options, IFileSystem fs) {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue()))) return true;
        if (string.IsNullOrWhiteSpace(options.Settings)) return false;

        SettingsJson? flagSettings;
        try {
            flagSettings = await SettingsLoader.LoadFlagSettingsAsync(fs, options.Settings).ConfigureAwait(false);
        } catch (ConfigurationException ex) {
            // --settings 本身非法时由后续配置加载 fail-fast 给出可行动错误，这里按「未声明端点」继续 Hub 路径
            Diag.WriteLine($"[HUB] --settings 读取失败，按默认 Hub 路径继续: {ex.Message}");
            return false;
        }

        return DeclaresEndpoint(flagSettings);
    }

    /// <summary>
    /// flag settings 是否声明了端点 — 优先取 <c>current.profile</c> 指向的 profile，其次任意声明 endpoint 的 vendor。
    /// </summary>
    private static bool DeclaresEndpoint(SettingsJson? settings) {
        if (settings?.Vendor is not { Count: > 0 } vendor) return false;
        if (settings.TryGetActiveProfile(out var activeProfile) && !string.IsNullOrWhiteSpace(activeProfile.Endpoint)) return true;
        foreach (var profile in vendor.Values) {
            if (!string.IsNullOrWhiteSpace(profile.Endpoint)) return true;
        }
        return false;
    }

    /// <summary>
    /// 检查是否允许 Hub 不可达时回退到直接连接模式 — 默认禁止，JCC_ALLOW_DIRECT_FALLBACK=1 启用
    /// </summary>
    private static bool IsDirectFallbackAllowed() {
        var value = Environment.GetEnvironmentVariable(JccEnvVar.AllowDirectFallback.ToValue());
        if (string.IsNullOrEmpty(value)) return false;
        return value.Equals("1", StringComparison.Ordinal)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 工具元命令的最小配置 — 只取 <c>settings.json</c> 的 current 段（UI 偏好/行为开关），
    /// 不构 <c>ProviderDefinitionRegistry</c>、不读模型目录、不探测 Hub。
    /// <para>Provider 留 <see cref="ProviderConfig"/> 的默认空值：这些命令不会发起模型请求，
    /// 需要模型的服务在 <c>SkipChatServices</c> 模式下本就未被启用。</para>
    /// </summary>
    private static async Task<WorkflowConfig> BuildToolCommandConfigAsync(IFileSystem fs) {
        var settings = await Core.Configuration.ConfigLoader.LoadSettingsJsonAsync(fs).ConfigureAwait(false);
        var config = new WorkflowConfig();
        if (settings?.Current is not { } current) return config;
        return config with {
            FastMode = current.FastMode ?? false,
            Language = current.Language,
            OutputStyle = current.OutputStyle,
            AutoMemoryEnabled = current.AutoMemoryEnabled ?? true,
            AutoDreamEnabled = current.AutoDreamEnabled ?? true,
            CleanupPeriodDays = current.CleanupPeriodDays ?? 30,
            ShowTurnDuration = current.ShowTurnDuration ?? true,
            PermissionExplainerEnabled = current.PermissionExplainerEnabled ?? true,
            MemoryAutoRecallEnabled = current.MemoryAutoRecallEnabled ?? true,
        };
    }

    /// <summary>
    /// 直接连接模式配置加载 — 使用环境变量和 settings.json 中的供应商配置
    /// E2E 测试环境使用此模式：JCC_ENDPOINT 指向 MockServer，OPENAI_API_KEY 等环境变量直接配置
    /// </summary>
    private static async Task<WorkflowConfig> LoadDirectConfigAsync(
        CommandLineOptions options,
        IFileSystem fs,
        IModelConfigLoader? modelConfigLoader) {
        // logger factory 只服务本路径（ProviderDefinitionRegistry / ConfigLoader 的诊断输出）。
        // 建在调用方会让 Hub 路径（绝大多数调用）白付一次 LoggerFactory.Create —— 实测 27ms。
        var configLogLevel = JoinCode.Abstractions.Utils.Diagnostics.Diag.IsDebugLog ? LogLevel.Debug : LogLevel.Warning;
        using var configLoggerFactory = LoggerFactory.Create(b => b.AddProvider(new Core.Configuration.StderrLoggerProvider(configLogLevel)));

        modelConfigLoader ??= new ModelConfigLoader();
        var registry = await Core.Configuration.Providers.ProviderDefinitionRegistry.CreateAsync(
            modelConfigLoader,
            logger: configLoggerFactory.CreateLogger<Core.Configuration.Providers.ProviderDefinitionRegistry>()).ConfigureAwait(false);

        var loader = new Core.Configuration.ConfigLoader(
            registry: registry,
            modelConfigLoader: modelConfigLoader,
            loggerFactory: configLoggerFactory) {
            SkipProviderValidation = options.Skip.ProviderValidation
        };

        var config = await loader.LoadConfigAsync(fs, flagSettingsSource: options.Settings).ConfigureAwait(false);

        config = await new Core.Configuration.SettingsMapper(registry).ApplyEnvOverridesAsync(config).ConfigureAwait(false);
        ApplyCompactionRuntime(config);

        if (options.IsPipeMode)
            config = config with { PipeEndpoint = new PipeTransportConfig { PipeName = options.PipeName ?? throw new InvalidOperationException("PipeName required in pipe mode") } };

        return config;
    }

    /// <summary>
    /// ADR 0155: Hub 模式配置加载 — 跳过所有 Provider 配置，直接使用 Hub 协议
    /// 客户端只需要 Hub endpoint（固定 http://localhost:3457），不需要 API Key、ProviderDefinitionRegistry
    /// </summary>
    private static async Task<WorkflowConfig> LoadHubConfigAsync(IFileSystem fs, CommandLineOptions options, IModelConfigLoader? modelConfigLoader = null) {
        const string hubEndpoint = "http://localhost:3457";
        var swSettings = JoinCode.Abstractions.Utils.PerfTimer.Start("  Hub.Settings");
        var settings = await Core.Configuration.ConfigLoader.LoadSettingsJsonAsync(fs).ConfigureAwait(false);
        swSettings?.Stop();
        var agentId = $"agent-{Guid.NewGuid():N}"[..16];
        var swReg = JoinCode.Abstractions.Utils.PerfTimer.Start("  Hub.RegisterAgent(HTTP)");
        await RegisterAgentAsync(hubEndpoint, AgentId.From(agentId)).ConfigureAwait(false);
        swReg?.Stop();
        var config = BuildHubBaseConfig(hubEndpoint, AgentId.From(agentId));
        if (settings is not null) config = ApplyHubSettings(config, settings);
        var swSandbox = JoinCode.Abstractions.Utils.PerfTimer.Start("  Hub.ApplySandboxConfig");
        config = await Core.Configuration.ConfigLoader.ApplySandboxConfigAsync(config, fs, options.Settings).ConfigureAwait(false);
        swSandbox?.Stop();
        var swCfgDefault = JoinCode.Abstractions.Utils.PerfTimer.Start("  Hub.FetchConfigDefault(HTTP)");
        var hubConfig = await TryFetchHubConfigDefaultAsync().ConfigureAwait(false);
        swCfgDefault?.Stop();
        var configuredModel = ResolveHubConfiguredModel(options, settings, hubConfig);
        var swModels = JoinCode.Abstractions.Utils.PerfTimer.Start("  Hub.FetchModels(HTTP)");
        config = await FetchHubModelsWithErrorsAsync(config, configuredModel, modelConfigLoader, options.Vendor, !string.IsNullOrWhiteSpace(options.Model), string.IsNullOrWhiteSpace(options.Vendor) ? hubConfig?.CurrentProfile : null).ConfigureAwait(false);
        swModels?.Stop();
        if (hubConfig is not null) await WriteHubConfigDefaultAsync(fs, settings, hubConfig).ConfigureAwait(false);
        return await FinalizeHubConfigAsync(fs, config, options).ConfigureAwait(false);
    }

    private static WorkflowConfig BuildHubBaseConfig(string hubEndpoint, AgentId agentId) => new WorkflowConfig {
        Provider = new ProviderConfig {
            Vendor = "hub",
            Protocol = ProtocolKind.Hub.ToValue(),
            Endpoint = hubEndpoint,
            ApiKey = string.Empty,
            ModelId = string.Empty,
            Definition = null,
            AgentId = agentId,
        }
    };

    private static WorkflowConfig ApplyHubSettings(WorkflowConfig config, SettingsJson settings) {
        config = config with {
            FastMode = settings.Current?.FastMode ?? false,
            Language = settings.Current?.Language,
            OutputStyle = settings.Current?.OutputStyle,
            AutoMemoryEnabled = settings.Current?.AutoMemoryEnabled ?? true,
            AutoDreamEnabled = settings.Current?.AutoDreamEnabled ?? true,
            CleanupPeriodDays = settings.Current?.CleanupPeriodDays ?? 30,
            ShowTurnDuration = settings.Current?.ShowTurnDuration ?? true,
            PermissionExplainerEnabled = settings.Current?.PermissionExplainerEnabled ?? true,
            MemoryAutoRecallEnabled = settings.Current?.MemoryAutoRecallEnabled ?? true,
            AutoCompactEnabled = settings.Current?.AutoCompactEnabled ?? true,
            FileCheckpointingEnabled = settings.Current?.FileCheckpointingEnabled ?? true,
            CompactionMode = JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.NormalizeStrategyValue(settings.Current?.CompactionMode),
            CompactionModelProactive = settings.Current?.CompactionModelProactive ?? false,
        };
        Core.Configuration.SettingsMapper.InjectEnvFromSettings(settings);
        ApplyCompactionRuntime(config);
        if (settings.Current?.DebugLog == true) Diag.EnableDebugLog();
        return config;
    }

    /// <summary>把启动配置里的用户压缩策略写入运行期单例（/compaction 与压缩路由共用）。</summary>
    private static void ApplyCompactionRuntime(WorkflowConfig config) {
        var normalized = JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.NormalizeStrategyValue(config.CompactionMode);
        if (JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.TryParseStrategy(normalized, out var strategy)) {
            JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetStrategy(strategy);
        }
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetModelProactive(config.CompactionModelProactive);
    }

    private static async Task<HubConfigDefaultResponse?> TryFetchHubConfigDefaultAsync() {
        try {
            return await FetchHubConfigDefaultAsync().ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[HUB] 从服务端获取供应商配置失败: {ex.Message}");
            return null;
        }
    }

    private static string? ResolveHubConfiguredModel(CommandLineOptions options, SettingsJson? settings, HubConfigDefaultResponse? hubConfig) {
        if (!string.IsNullOrWhiteSpace(options.Model)) return options.Model;
        var preferredProvider = string.IsNullOrWhiteSpace(options.Vendor) ? hubConfig?.CurrentProfile : null;
        if (settings is not null && settings.TryGetActiveProfile(out var activeProfile) && !string.IsNullOrWhiteSpace(activeProfile.Model))
            return activeProfile.Model;
        return GetHubCurrentModel(hubConfig, preferredProvider);
    }

    private static async Task<WorkflowConfig> FetchHubModelsWithErrorsAsync(WorkflowConfig config, string? configuredModel, IModelConfigLoader? modelConfigLoader, string? vendor, bool explicitModel, string? preferredProvider) {
        try {
            return await FetchHubModelsAsync(config, configuredModel, modelConfigLoader, vendor, explicitModel, preferredProvider).ConfigureAwait(false);
        } catch (ArgumentException ex) {
            throw new InvalidOperationException(ex.Message, ex);
        } catch (Exception ex) {
            throw new InvalidOperationException($"Hub /v1/models 端点不可达: {ex.Message}", ex);
        }
    }

    private static async Task<WorkflowConfig> FinalizeHubConfigAsync(IFileSystem fs, WorkflowConfig config, CommandLineOptions options) {
        var swRules = JoinCode.Abstractions.Utils.PerfTimer.Start("  Hub.LoadRules");
        var projectDir = fs.GetCurrentDirectory();
        await using var rulesLoader = new Core.Configuration.ProjectRulesLoader(fs);
        var projectRules = await rulesLoader.LoadRulesAsync(projectDir).ConfigureAwait(false);
        var externalRulesLoader = new Core.Configuration.ExternalRulesLoader(fs);
        var externalRules = await externalRulesLoader.LoadProjectRulesAsync(projectDir).ConfigureAwait(false);
        swRules?.Stop();
        config = config with { ProjectRules = projectRules, ExternalRules = externalRules };
        if (options.IsPipeMode)
            config = config with { PipeEndpoint = new PipeTransportConfig { PipeName = options.PipeName ?? throw new InvalidOperationException("PipeName required in pipe mode") } };
        return config;
    }

    private static async Task<bool> IsHubServerAvailableAsync() {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("EngineApplicationBuilder.TimeoutMs") };
            var response = await client.GetAsync("http://localhost:3457/health").ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        } catch {
            return false;
        }
    }

    /// <summary>
    /// 校验 CLI 显式 --model 是否命中 Hub 可用模型（含 --vendor 筛选范围）— 不命中即参数错误，
    /// 不允许静默回退到别的模型（请求会发往用户没选的模型）。
    /// </summary>
    /// <param name="availableModels">Hub /v1/models 返回的模型。</param>
    /// <param name="configuredModel">CLI 显式指定的模型名。</param>
    /// <param name="vendorFilter">--vendor 筛选（null/空 = 不限供应商）。</param>
    /// <exception cref="ArgumentException">指定的模型不在可用列表中。</exception>
    internal static void ValidateExplicitModel(IReadOnlyList<HubModelInfo> availableModels, string? configuredModel, string? vendorFilter) {
        if (string.IsNullOrWhiteSpace(configuredModel)) return;

        var candidates = string.IsNullOrWhiteSpace(vendorFilter)
            ? availableModels
            : availableModels.Where(m => string.Equals(m.Provider, vendorFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (candidates.Any(m => string.Equals(m.Name, configuredModel, StringComparison.OrdinalIgnoreCase))) return;

        var names = candidates
            .Select(m => m.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var preview = string.Join(", ", names.Take(20));
        var suffix = names.Count > 20 ? $" 等 {names.Count} 个" : "";
        var scope = string.IsNullOrWhiteSpace(vendorFilter) ? "不在 Hub 可用模型中" : $"不在供应商 {vendorFilter} 的可用模型中";
        throw new ArgumentException($"--model '{configuredModel}' {scope}（可用: {preview}{suffix}）");
    }

    /// <summary>
    /// 从服务端返回的模型列表中选择模型 — 优先使用 --vendor 筛选，再匹配配置的模型。
    /// 启动装配与 TUI 登录后刷新共用同一选择规则（TASK188）。
    /// </summary>
    public static HubModelInfo SelectHubModel(List<HubModelInfo> availableModels, string? configuredModel, string? vendorFilter) {
        var candidates = availableModels;
        if (!string.IsNullOrEmpty(vendorFilter)) {
            candidates = availableModels
                .Where(m => string.Equals(m.Provider, vendorFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (candidates.Count > 0) {
                Diag.WriteLine($"[HUB] --vendor {vendorFilter} 筛选到 {candidates.Count} 个模型");
            } else {
                Diag.WriteLine($"[HUB] --vendor {vendorFilter} 无匹配模型，使用全部 {availableModels.Count} 个模型");
                candidates = availableModels;
            }
        }

        if (!string.IsNullOrEmpty(configuredModel)) {
            var match = candidates.FirstOrDefault(m =>
                string.Equals(m.Name, configuredModel, StringComparison.OrdinalIgnoreCase));
            if (match is not null) {
                Diag.WriteLine($"[HUB] 配置的模型 {configuredModel} 在可用列表中，使用它");
                return match;
            }
            Diag.WriteLine($"[HUB] 配置的模型 {configuredModel} 不在可用列表中，使用第一个可用模型: {candidates[0].Name}");
        }
        return candidates[0];
    }

    /// <summary>Hub 当前 profile 的已选模型 — 本地 settings 的模型为空时以 Hub 为准，避免 banner 与 Hub 的当前模型不一致。</summary>
    private static string? GetHubCurrentModel(HubConfigDefaultResponse? configDefault, string? providerName) {
        if (configDefault is null || string.IsNullOrWhiteSpace(providerName)) return null;
        return configDefault.Vendor.TryGetValue(providerName, out var vendor) && !string.IsNullOrWhiteSpace(vendor.Model)
            ? vendor.Model
            : null;
    }

    /// <summary>
    /// 从 Hub /v1/models 获取模型列表并灌入 ModelConfigLoader
    /// </summary>
    private static async Task<WorkflowConfig> FetchHubModelsAsync(
        WorkflowConfig config, string? configuredModel, IModelConfigLoader? modelConfigLoader,
        string? vendorFilter = null, bool requireConfiguredModel = false, string? preferredProvider = null) {
        using var modelClient = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("EngineApplicationBuilder.Timeout1Ms") };
        var modelsResponse = await modelClient.GetAsync("http://localhost:3457/v1/models").ConfigureAwait(false);
        if (!modelsResponse.IsSuccessStatusCode) {
            Diag.WriteLine($"[HUB] /v1/models 返回 {(int)modelsResponse.StatusCode} — 无可用模型");
            return config;
        }

        var modelsJsonRaw = await modelsResponse.Content.ReadAsStringAsync().ConfigureAwait(false);
        var modelsData = RelaxedJsonSerializer.Deserialize(modelsJsonRaw, HubModelsJsonContext.Default.HubModelsResponse);
        if (modelsData?.Data is null || modelsData.Data.Count == 0) {
            Diag.WriteLine($"[HUB] /v1/models 目录为空（body={modelsJsonRaw.Length}B）—— Hub 侧还没有任何供应商拉到模型");
            return config;
        }

        // 无效 --vendor 不允许静默回退到别的供应商 —— 请求可能被发往用户没选的供应商
        if (!string.IsNullOrWhiteSpace(vendorFilter)
            && !modelsData.Data.Any(m => string.Equals(m.Provider, vendorFilter, StringComparison.OrdinalIgnoreCase))) {
            var available = string.Join(", ", modelsData.Data
                .Select(m => m.Provider)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase));
            throw new ArgumentException($"--vendor '{vendorFilter}' 不在 Hub 可用供应商中（可用: {available}）");
        }

        if (requireConfiguredModel) ValidateExplicitModel(modelsData.Data, configuredModel, vendorFilter);

        var selectedModel = SelectHubModel(modelsData.Data, configuredModel, vendorFilter ?? preferredProvider);
        config = config with { Provider = config.Provider with {
            ModelId = selectedModel.Name,
            Vendor = selectedModel.Provider,
        } };
        Diag.WriteLine($"[HUB] 从服务端获取 {modelsData.Data.Count} 个模型，使用: {selectedModel.Name} (provider={selectedModel.Provider})");

        if (modelConfigLoader is not null) {
            ApplyHubModelsToConfigLoader(modelConfigLoader, modelsData.Data, selectedModel);
        }

        return config;
    }

    /// <summary>
    /// 将 Hub /v1/models 返回的模型信息灌入 ModelConfigLoader — 按 Provider 分组构造 ModelProviderConfig。
    /// 启动装配与 TUI 登录后刷新共用（TASK188）。
    /// </summary>
    public static void ApplyHubModelsToConfigLoader(IModelConfigLoader loader, List<HubModelInfo> models, HubModelInfo selectedModel) {
        var providers = new Dictionary<string, ModelProviderConfig>(StringComparer.OrdinalIgnoreCase);

        foreach (var model in models) {
            if (!providers.TryGetValue(model.Provider, out var providerConfig)) {
                providerConfig = new ModelProviderConfig();
                providers[model.Provider] = providerConfig;
            }

            var isDefault = string.Equals(model.Name, selectedModel.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(model.Provider, selectedModel.Provider, StringComparison.OrdinalIgnoreCase);

            var modelItem = new ModelItemConfig {
                Id = model.Name,
                DisplayName = model.Name,
                ContextWindow = model.ContextWindow,
                Description = model.Available ? string.Empty : "无可用凭据（Key 未配置或已被上游拒绝）",
            };

            if (isDefault) {
                providers[model.Provider] = providerConfig with { DefaultModelId = model.Name };
            }

            providerConfig.Models.Add(modelItem);
        }

        loader.ApplyProviders(providers);
    }

    /// <summary>
    /// 从 Hub /config/default 获取供应商配置，首次启动时写入本地 settings.json
    /// </summary>
    private static async Task<HubConfigDefaultResponse?> FetchHubConfigDefaultAsync() {
        using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("EngineApplicationBuilder.Timeout2Ms") };
        var response = await client.GetAsync("http://localhost:3457/config/default").ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            Diag.WriteLine($"[HUB] /config/default 返回 {response.StatusCode}");
            return null;
        }

        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        var configDefault = RelaxedJsonSerializer.Deserialize(json, HubConfigJsonContext.Default.HubConfigDefaultResponse);
        if (configDefault is null || configDefault.Vendor.Count == 0) {
            Diag.WriteLine("[HUB] /config/default 返回空配置");
            return null;
        }

        Diag.WriteLine($"[HUB] /config/default 获取 {configDefault.Vendor.Count} 个供应商配置，currentProfile={configDefault.CurrentProfile}");
        return configDefault;
    }

    /// <summary>首次启动写入本地 vendor 配置（已有配置不覆盖）— 调用点必须在模型拉取之后。</summary>
    private static async Task WriteHubConfigDefaultAsync(
        IFileSystem fs, SettingsJson? existingSettings, HubConfigDefaultResponse configDefault) {
        if (existingSettings is not null && existingSettings.Vendor is { Count: > 0 }) {
            Diag.WriteLine("[HUB] 本地已有 vendor 配置，跳过写入");
            return;
        }

        // 将 Hub 返回的配置转换为 SettingsJson 格式并写入本地（yml 用户格式，ADR 0176）
        var settingsToWrite = ConvertHubConfigToSettingsJson(configDefault, existingSettings);
        var settingsPath = System.IO.Path.Combine(AppDataConstants.Paths.JccDirectory, AppDataConstants.SettingsFileName);
        var settingsJson = RelaxedJsonSerializer.Serialize(settingsToWrite, ConfigIndentedJsonContext.Default);
        await Core.Configuration.ConfigFileFormat.WriteAsync(fs, settingsPath, settingsJson).ConfigureAwait(false);
        Diag.WriteLine($"[HUB] 已将供应商配置写入 {settingsPath}");
    }

    /// <summary>
    /// 将 Hub /config/default 响应转换为 SettingsJson 格式
    /// </summary>
    private static SettingsJson ConvertHubConfigToSettingsJson(HubConfigDefaultResponse configDefault, SettingsJson? existingSettings) {
        var vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, entry) in configDefault.Vendor) {
            var models = (entry.Models ?? []).Select(m => new ModelItemConfig {
                Id = m.Id,
                DisplayName = string.IsNullOrEmpty(m.DisplayName) ? m.Id : m.DisplayName,
                ContextWindow = m.ContextWindow,
            }).ToList();

            vendor[name] = new ProfileSettings {
                Provider = entry.Provider,
                Protocol = entry.Protocol,
                Endpoint = entry.Endpoint,
                ApiKeyEnvVar = entry.ApiKeyEnvVar,
                Model = entry.Model,
                Models = models,
            };
        }

        return new SettingsJson {
            Vendor = vendor,
            Current = new CurrentSettings {
                Profile = configDefault.CurrentProfile,
                FastMode = existingSettings?.Current?.FastMode ?? false,
                Language = existingSettings?.Current?.Language,
                OutputStyle = existingSettings?.Current?.OutputStyle,
                AutoMemoryEnabled = existingSettings?.Current?.AutoMemoryEnabled ?? true,
                AutoDreamEnabled = existingSettings?.Current?.AutoDreamEnabled ?? true,
                CleanupPeriodDays = existingSettings?.Current?.CleanupPeriodDays ?? 30,
                ShowTurnDuration = existingSettings?.Current?.ShowTurnDuration ?? true,
                PermissionExplainerEnabled = existingSettings?.Current?.PermissionExplainerEnabled ?? true,
                MemoryAutoRecallEnabled = existingSettings?.Current?.MemoryAutoRecallEnabled ?? true,
                AutoCompactEnabled = existingSettings?.Current?.AutoCompactEnabled ?? true,
                FileCheckpointingEnabled = existingSettings?.Current?.FileCheckpointingEnabled ?? true,
                CompactionMode = existingSettings?.Current?.CompactionMode,
                CompactionModelProactive = existingSettings?.Current?.CompactionModelProactive,
                DebugLog = existingSettings?.Current?.DebugLog ?? false,
            },
            AutoFetchModels = existingSettings?.AutoFetchModels ?? true,
        };
    }

    /// <summary>
    /// 向 Hub 服务端注册当前 Agent
    /// </summary>
    private static async Task RegisterAgentAsync(string hubEndpoint, AgentId agentId) {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("EngineApplicationBuilder.Timeout3Ms") };
            var requestBody = JsonSerializer.Serialize(
                new HubAgentRegisterRequest {
                    AgentId = agentId,
                    SessionId = SessionId.From($"session-{Guid.NewGuid():N}"[..18]),
                    Capabilities = [],
                },
                HubModelsJsonContext.Default.HubAgentRegisterRequest);
            using var content = new StringContent(requestBody, Encoding.UTF8, "application/json");
            var response = await client.PostAsync($"{hubEndpoint}/agent/register", content).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) {
                Diag.WriteLine($"[HUB] Agent 注册成功: {agentId}");
            } else {
                Diag.WriteLine($"[HUB] Agent 注册失败: {response.StatusCode}");
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[HUB] Agent 注册异常: {ex.Message}");
        }
    }

    /// <summary>
    /// 向 Hub 服务端注销当前 Agent
    /// </summary>
    public static async Task UnregisterAgentAsync(string hubEndpoint, AgentId agentId) {
        if (agentId.IsEmpty) return;
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("EngineApplicationBuilder.Timeout4Ms") };
            var requestBody = JsonSerializer.Serialize(
                new HubAgentUnregisterRequest { AgentId = agentId },
                HubModelsJsonContext.Default.HubAgentUnregisterRequest);
            using var content = new StringContent(requestBody, Encoding.UTF8, "application/json");
            var response = await client.PostAsync($"{hubEndpoint}/agent/unregister", content).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) {
                Diag.WriteLine($"[HUB] Agent 注销成功: {agentId}");
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[HUB] Agent 注销异常: {ex.Message}");
        }
    }
}
