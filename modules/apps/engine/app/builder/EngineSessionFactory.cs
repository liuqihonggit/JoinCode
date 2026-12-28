namespace JoinCode.App.Builder;

/// <summary>
/// 异步可释放 Host — 同时实现 <see cref="IHost"/> + <see cref="IAsyncDisposable"/>。
/// <para>Microsoft.Extensions.Hosting 的 IHost 接口只暴露同步 Dispose,但运行时 Host 实例实现 IAsyncDisposable。</para>
/// <para>此接口让编译时类型暴露 DisposeAsync,使调用方可用 <c>await using</c> 正确异步释放,</para>
/// <para>避免 <c>using var</c> 调同步 Dispose 在持有异步资源(Actor/Channel)时阻塞线程池导致 Consumer 死锁。</para>
/// </summary>
public interface IAsyncHost : IHost, IAsyncDisposable;

/// <summary>
/// 异步 Host 包装器 — 将 <see cref="IHost"/> 包装为 <see cref="IAsyncHost"/>。
/// <para>运行时 Host 实例已实现 IAsyncDisposable,此包装器仅让编译时类型暴露 DisposeAsync。</para>
/// <para>释放顺序保证:DisposeAsync 先收尾 <see cref="JoinCode.App.Modules.McpPluginBootstrapHandle"/>
/// (取消 + 等后台插件链完成)再释放内层 Host — 容器本体 dispose 先于后台链收尾时,插件
/// InitializeAsync 内服务解析撞 ObjectDisposedException(退出竞态,全宿主统一在此收口)。</para>
/// </summary>
internal sealed class AsyncHostWrapper : IAsyncHost {
    private readonly IHost _inner;
    /// <summary>构造函数 — 包装指定的 <paramref name="inner"/> Host 实例</summary>
    public AsyncHostWrapper(IHost inner) => _inner = inner;
    /// <summary>获取 DI 服务提供者 — 透传到内部 Host</summary>
    public IServiceProvider Services => _inner.Services;
    /// <summary>启动 Host — 透传到内部 Host</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) => _inner.StartAsync(cancellationToken);
    /// <summary>停止 Host — 透传到内部 Host</summary>
    public Task StopAsync(CancellationToken cancellationToken = default) => _inner.StopAsync(cancellationToken);
    /// <summary>同步释放 — 透传到内部 Host（后台链收尾由容器自身释放 Handle 单例兜底；
    /// 全量保序走 DisposeAsync 主路径，同步 Dispose 是死锁高危遗留调用面不动原语义）</summary>
    public void Dispose() => _inner.Dispose();
    /// <summary>异步释放 — 先收尾后台插件链（取消 + 无超时等待链完成，容器存活期内断链），
    /// 再释放内部 Host(优先 DisposeAsync,回退同步 Dispose)</summary>
    public async ValueTask DisposeAsync() {
        if (_inner.Services.GetService<JoinCode.App.Modules.McpPluginBootstrapHandle>() is { } bootstrap)
            await bootstrap.DisposeAsync().ConfigureAwait(false);
        if (_inner is IAsyncDisposable ad)
            await ad.DisposeAsync().ConfigureAwait(false);
        else
            _inner.Dispose();
    }
}

/// <summary>
/// 引擎会话工厂 — 收拢 LoadConfig + BuildHost + ConfigureModules + ShellCapabilityInit，
/// CLI 和 GUI 统一调用，消除双引擎初始化差异。
/// </summary>
public sealed class EngineSessionFactory {
    /// <summary>引擎会话创建结果 — 包含调用方所需的全部引擎对象</summary>
    public sealed class Result {
        /// <summary>DI 服务提供者 — 用于解析 IExecutionSettingsProvider、IConfigurationService 等辅助服务</summary>
        public required IServiceProvider Services { get; init; }

        /// <summary>聊天服务 — GUI StreamAsync / CLI NonInteractive 的主通道；null 表示 SkipChatServices 模式（工具元命令不需要）</summary>
        public IChatService? ChatService { get; init; }

        /// <summary>工作流配置 — CLI/GUI 读写 Vendor/ModelId 的共享实例</summary>
        public required WorkflowConfig Config { get; init; }

        /// <summary>
        /// 引擎会话 ID — 工厂统一生成并已 SwitchSession 注入 IChatContextManager，
        /// transcript 落盘/内存桶/meta 全部以此为准；调用方（CliSession 等）复用此值，
        /// 禁止各自再 Generate 造成双源分裂（对齐"sessionId 唯一数据源=引擎"原则）
        /// </summary>
        public required SessionId SessionId { get; init; }

        /// <summary>异步可释放 Host — 调用方用 <c>await using</c> 确保异步 DisposeAsync 释放,避免同步 Dispose 线程池死锁</summary>
        public required IAsyncHost Host { get; init; }
    }

    /// <summary>
    /// 创建 GUI/TUI 引擎会话 — 不含 PipeModule/CliModule（宿主不需要命名管道和终端交互），
    /// 含 HousekeepingModule（后台清理和实体回收）。
    /// extraModules: 宿主可传入额外模块（如 GuiInteractionModule/TuiInteractionModule/CliRegistrationModule）。
    /// loggerProvider: 宿主日志 provider（ADR 0100 表现层注入）；null 时引擎回退默认 console —
    /// TUI 宿主必须传静默 provider（Console 日志直写 stderr 会与 inline 渲染交错，光标追踪错乱致残影）。
    /// </summary>
    public static async Task<Result> CreateGuiSessionAsync(
        IEnumerable<IAppModule>? extraModules = null,
        ILoggerProvider? loggerProvider = null,
        CancellationToken cancellationToken = default) {
        var fs = IO.FileSystem.FileSystemFactory.Create();
        var options = new CommandLineOptions {
            NonInteractive = true,
            TrustWorkspace = true,
        };

        // GUI/TUI 宿主与 CLI 分属不同程序集，但装配顺序来自同一份 resources/app/modules.yaml：
        // 本程序集（JoinCode.Engine）负责 gui profile，由 AppModule.Generator 生成 AppModuleCatalog。
        // 顺序与内容都不再由代码手写 —— 加模块改 YAML，加错名字编译期就报错。
        var modules = new List<IAppModule>(GuiModuleCatalog.Create());
        if (extraModules is not null)
            modules.AddRange(extraModules);

        return await CreateSessionAsync(options, fs, modules, loggerProvider, cancellationToken, clearPipeEndpoint: true).ConfigureAwait(false);
    }

    /// <summary>
    /// 通用会话创建 — LoadConfig → BuildHost → ConfigureModules → ShellCapabilityInit。
    /// 模块列表与日志 provider 由宿主决定（CLI 宿主经 CliSessionFactory 传入 CLI 模块与 ConsoleActor provider）。
    /// </summary>
    /// <param name="options">启动选项 — 引擎配置加载与 DI 注册共用</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="modules">宿主选定的模块列表（按传入顺序执行，顺序由 resources/app/modules.yaml 声明）</param>
    /// <param name="loggerProvider">宿主日志 provider（ADR 0100 表现层注入）；null 时引擎回退默认 console</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="clearPipeEndpoint">是否清除 PipeEndpoint 配置（GUI/TUI 会话无命名管道）</param>
    public static async Task<Result> CreateSessionAsync(
        CommandLineOptions options,
        IFileSystem fs,
        IEnumerable<IAppModule> modules,
        ILoggerProvider? loggerProvider = null,
        CancellationToken cancellationToken = default,
        bool clearPipeEndpoint = false) {
        // 时钟测试接缝（TASK164 §5.3）：-p / GUI / TUI 主路径不经过 RunSubCommandAsync，
        // 若只挂在子命令入口，JCC_TEST_CLOCK_* 在真正跑会话的路径上就是死配置。
        // 未设置时是一次静态字段判空，零分配、零对象构造。
        await Infrastructure.Time.ClockSeam.SelfCheckAsync().ConfigureAwait(false);

        // 项目足迹守卫（ADR 0258）：项目本地 .jcc/ 只写进 git 本地 info/exclude，避免 /commit 的 add -A 把工具状态带进用户提交
        await EnsureProjectGitExcludeAsync(fs, cancellationToken).ConfigureAwait(false);

        var sw0 = PerfTimer.Start("EnsureConfigFiles");
        await EngineConfigInitializer.EnsureConfigFilesExistAsync(fs).ConfigureAwait(false);
        sw0?.Stop();

        var sw1 = PerfTimer.Start("LoadConfig");
        var modelConfigLoader = new ModelConfigLoader();
        var config = await EngineApplicationBuilder.LoadConfigAsync(options, fs, modelConfigLoader).ConfigureAwait(false);
        sw1?.Stop();

        if (clearPipeEndpoint)
            config = config with { PipeEndpoint = null };

        var builder = new EngineApplicationBuilder();
        foreach (var module in modules)
            builder = builder.UseModule(module);

        var sw2 = PerfTimer.Start("BuildHost(DI)");
        var host = builder.BuildHost(config, options, loggerProvider);
        sw2?.Stop();

        var sw3 = PerfTimer.Start("ConfigureModules");
        await builder.ConfigureModulesAsync(host.Services).ConfigureAwait(false);
        sw3?.Stop();

        // 统一会话 ID — 工厂生成一次，引擎内存桶 + transcript 落盘 + 调用方（CliSession 等）三方同源。
        // 此前 CLI/GUI/TUI 各自管理 sessionId（CLI=CliSession.Generate、GUI=GUID、TUI=引擎 default），
        // transcript 落盘下沉到 TranscriptPersistMiddleware 后，sessionId 唯一数据源必须是引擎
        var engineSessionId = SessionId.From(SessionIdGenerator.Generate());
        host.Services.GetService<IChatContextManager>()?.SwitchSession(engineSessionId);

        await InitializeRuntimeServicesAsync(host.Services, modelConfigLoader, options, fs, cancellationToken).ConfigureAwait(false);

        // 这一句是启动路径上最后一个重量级同步动作：GetRequiredService<IChatService>() 会把
        // 整条聊天服务链（LLM provider、agent、middleware pipeline）全部实例化并 JIT。
        // 单独打点，否则它会混在 CreateCliSessionAsync 的「其它」里看不出来。
        var swChat = PerfTimer.Start("ChatService(急切解析)");
        var chatService = options.Skip.ChatServices
            ? null
            : host.Services.GetRequiredService<IChatService>();
        swChat?.Stop();

        PerfTimer.Mark("会话就绪（启动结束，此后才是模型/回合耗时）");

        return new Result {
            Services = host.Services,
            ChatService = chatService,
            Config = config,
            SessionId = engineSessionId,
            Host = new AsyncHostWrapper(host),
        };
    }

    /// <summary>项目足迹守卫 — 会话创建时确保项目本地 .jcc/ 已被 git 本地 info/exclude 排除（ADR 0258）。</summary>
    private static async Task EnsureProjectGitExcludeAsync(IFileSystem fs, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.ProjectFootprintGitExcludeEnabled) return;
        var footprintChanged = await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (footprintChanged) Diag.WriteLine("[FOOTPRINT] 已将项目 .jcc/ 写入 git 本地 info/exclude");
    }

    /// <summary>
    /// 启动 SessionToolMap 监控 — 它同时推进 IActiveRuntimeClock（ADR 0177）。
    /// <para>宿主从未调用 IHost.StartAsync，托管服务不会自动启动；这里显式激活监控循环，
    /// 否则活跃时钟恒为 0、ToolTaskHost 的后台任务 Elapsed 永远是 0s，看门狗阈值永不命中
    /// （2026-12-19 真机 5 秒模拟暴露）。</para>
    /// </summary>
    private static async Task StartSessionToolMapMonitoringAsync(IServiceProvider services, CancellationToken cancellationToken) {
        var monitor = services.GetService<Core.DependencyInjection.SessionToolMapMonitoringHostedService>();
        if (monitor is null)
            return;
        await monitor.StartAsync(cancellationToken).ConfigureAwait(false);
        Diag.WriteLine("[SESSION-TOOLMAP] monitoring started (active runtime clock advancing)");
    }

    /// <summary>
    /// 启动会话级常驻看门狗监控（ADR 0227）— 独立后台循环跨查询扫描并主动唤醒空闲会话。
    /// <para>宿主不调用 IHost.StartAsync，必须在这里显式启动托管服务；容器释放时 Dispose 会幂等收尾。</para>
    /// </summary>
    private static async Task StartToolTaskWatchdogMonitorAsync(IServiceProvider services, CancellationToken cancellationToken) {
        var hosted = services.GetService<Core.DependencyInjection.ToolTaskWatchdogMonitorHostedService>();
        if (hosted is null)
            return;
        await hosted.StartAsync(cancellationToken).ConfigureAwait(false);
        Diag.WriteLine("[WATCHDOG] monitor hosted service started (session-level resident)");
    }

    /// <summary>
    /// 初始化运行期服务 — 同步模型配置、灌入持久化工作目录、启动模型拉取与配置热重载
    /// </summary>
    private static async Task InitializeRuntimeServicesAsync(
        IServiceProvider services,
        ModelConfigLoader modelConfigLoader,
        CommandLineOptions options,
        IFileSystem fs,
        CancellationToken cancellationToken) {
        SyncModelConfigToDi(services, modelConfigLoader);

        if (!options.Skip.ChatServices) {
            await SeedWorkspaceDirectoriesAsync(services, fs, cancellationToken).ConfigureAwait(false);
            Core.DependencyInjection.ShellCapabilityInitializer.Initialize(
                fs, services.GetService<ILogger<EngineSessionFactory>>());
            await StartSessionToolMapMonitoringAsync(services, cancellationToken).ConfigureAwait(false);
            await StartToolTaskWatchdogMonitorAsync(services, cancellationToken).ConfigureAwait(false);
        }

        if (!options.Skip.ModelFetch && !IsEnvSkipModelFetch())
            StartModelFetchBackground(fs, services, cancellationToken);

        if (options.NeedsConfigHotReload)
            StartConfigChangeMonitoring(fs, services);
    }

    /// <summary>
    /// 启动时把 settings 中持久化的额外工作目录（/add-dir --remember）灌入会话工作区。
    /// <para>WorkspaceService 只持有会话内集合：不加载的话，保存成功的新目录在下一个会话里
    /// /add-dir 与 /permissions workspace 都看不到，用户会认为 --remember 没生效。</para>
    /// </summary>
    private static async Task SeedWorkspaceDirectoriesAsync(IServiceProvider services, IFileSystem fs, CancellationToken cancellationToken) {
        if (services.GetService<IWorkspaceService>() is not { } workspace) return;

        try {
            var settings = await SettingsLoader.LoadUserSettingsAsync(fs, cancellationToken).ConfigureAwait(false);
            var directories = settings?.Current?.Permissions?.AdditionalDirectories;
            if (directories is not { Count: > 0 }) return;

            foreach (var directory in directories) {
                if (string.IsNullOrWhiteSpace(directory)) continue;
                // 已失效的持久化目录不进入会话，避免列表里出现不存在的路径
                if (!fs.DirectoryExists(directory)) continue;
                workspace.AddDirectory(directory);
            }
        } catch (Exception ex) {
            services.GetService<ILogger<EngineSessionFactory>>()?.LogWarning(ex, "[EngineSessionFactory] 加载持久化工作目录失败，不影响启动");
        }
    }

    /// <summary>
    /// 将预创建的 ModelConfigLoader 数据同步到 DI 单例
    /// <para>LoadConfigAsync 在 DI 容器构建前运行，用独立 ModelConfigLoader 实例加载 providers</para>
    /// <para>DI 容器构建后 IModelConfigLoader 单例为空，需将 providers 数据灌入 DI 单例</para>
    /// <para>否则 SessionController.DetectModalityMismatch 从 DI 获取空实例，导致模态校验误报</para>
    /// </summary>
    private static void SyncModelConfigToDi(IServiceProvider services, IModelConfigLoader source) {
        var diModelConfigLoader = services.GetService<IModelConfigLoader>();
        if (diModelConfigLoader is null || diModelConfigLoader == source) return;

        diModelConfigLoader.ApplyProviders(source.Config.Providers);
    }

    /// <summary>
    /// 检查 JCC_SKIP_MODEL_FETCH 环境变量 — 设为 1/true/yes 时跳过启动时 model list 拉取
    /// <para>用于 E2E 测试/本地调试：避免对 api.openai.com 等公网 endpoint 发起连接导致 30 秒超时</para>
    /// </summary>
    private static bool IsEnvSkipModelFetch() {
        var value = Environment.GetEnvironmentVariable(JccEnvVar.SkipModelFetch.ToValue());
        return value is "1" or "true" or "yes";
    }

    /// <summary>
    /// 启动配置文件变更监控（TASK130-A8）— AGENTS.md / rules / commands / settings.json 热重载的唯一入口。
    /// <para>
    /// `IConfigChangeNotifier.StartMonitoring` 全仓原本只有 chatinit 的 `config-change-start-mw` 一处在调，
    /// 而 chatinit 在主代理路径不可达（`ChatInitContext.ToolUseContext` 是 required，app 层从不构造
    /// `ToolUseContext`），所以热重载**从未启动**过。这里在 CLI 与 TUI 共用的会话创建入口启动一次；
    /// `StartMonitoring` 内部是先停后启的幂等命令，重复调用不会叠加 watcher。
    /// </para>
    /// <para>
    /// 仅长驻会话调用（由 <see cref="CommandLineOptions.NeedsConfigHotReload"/> 判定）：一次性 -p 进程
    /// 没有热重载消费者，却要承担 watcher 在退出链上的 Dispose 成本，详见 TASK130-A8 回头修正。
    /// </para>
    /// </summary>
    private static void StartConfigChangeMonitoring(IFileSystem fs, IServiceProvider services) {
        var notifier = services.GetService<IConfigChangeNotifier>();
        if (notifier is null) {
            return;
        }

        var workingDir = fs.GetCurrentDirectory();
        notifier.StartMonitoring(workingDir);
        Diag.WriteLine($"[CONFIG-WATCH] start dir={workingDir}");
    }

    /// <summary>
    /// 启动非阻塞并行模型列表拉取 — 后台执行，失败不影响启动
    /// 拉取完成后写回 settings.json，由现有文件监控链路自动刷新内存和GUI
    /// </summary>
    private static void StartModelFetchBackground(
        IFileSystem fs,
        IServiceProvider services,
        CancellationToken cancellationToken) {
        _ = FireAndForgetTask<Unit>.Run(async ct => {
            try {
                var settings = await SettingsLoader.LoadUserSettingsAsync(fs, cancellationToken).ConfigureAwait(false);
                if (settings is null || !settings.AutoFetchModels) return;

                var httpProvider = HttpClientProviderFactory.Create();
                var changeNotifier = services.GetService<IConfigChangeNotifier>();
                var fetcher = new ModelListFetcher(httpProvider, fs, services.GetService<ILogger<ModelListFetcher>>());
                var writer = new SettingsJsonModelWriter(fs, changeNotifier, services.GetService<ILogger<SettingsJsonModelWriter>>());
                var startupService = new ModelFetchStartupService(fetcher, writer, services.GetService<ISettingsChangeApplier>(), services.GetService<ILogger<ModelFetchStartupService>>());

                await startupService.ExecuteAsync(settings, cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                services.GetService<ILogger<EngineSessionFactory>>()?.LogWarning(ex, "[EngineSessionFactory] 模型列表后台拉取失败，不影响启动");
            }
        }, "model-fetch");
    }
}