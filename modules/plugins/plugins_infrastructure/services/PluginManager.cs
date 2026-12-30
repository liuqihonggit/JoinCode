
namespace Core.Plugins;

/// <summary>
/// 插件管理器 — 基于 Actor 模型串行处理插件加载/卸载，管理工作流插件、外部进程插件和 native DLL 插件的生命周期
/// </summary>
public partial class PluginManager : ActorBase<PluginManagerCommand, PluginManagerOutput>, IPluginManager {
    private readonly PluginManagerDependencies _deps;
    private readonly PluginManagerState _state;

    /// <summary>插件生命周期跟踪器 — 撤销链+加载顺序（Consumer 线程独占）</summary>

    /// <summary>每个插件的资源 ObjectId — 按 ObjectType 分组 + LongRangeSet 区间压缩(ADR 0117),卸载后用于扫描验证</summary>

    /// <summary>插件黑名单 — 卸载泄漏的插件加入,拒绝再次加载(方案B C4)</summary>

    /// <summary>插件依赖图 — 动态拓扑解析(ADR 0098 维度11整合)</summary>


    private IResourceReferenceGraph? ReferenceGraph => _state.ReferenceGraph ??= _deps.ServiceProvider?.GetService<IResourceReferenceGraph>();
    private PluginResourceScanner ResourceScanner => _state.ResourceScanner ??= new(_deps.LoggerFactory?.CreateLogger<PluginResourceScanner>());
    private IAppEventBus? EventBus => _state.EventBus ??= _deps.ServiceProvider?.GetService<IAppEventBus>();

    /// <summary>插件加载完成事件 — 参数为插件名称</summary>
    public event EventHandler<string>? PluginLoaded;
    /// <summary>插件卸载开始事件 — 参数为插件名称</summary>
    public event EventHandler<string>? PluginUnloading;

    /// <summary>插件诊断事件 — 撤销失败/ALC泄漏等(ADR 0098 维度11)</summary>
    public event EventHandler<PluginDiagnostic>? OnDiagnostic;

    /// <summary>诊断历史记录(Consumer 线程独占)</summary>

    /// <summary>已加载的全部插件名称（工作流 + 外部 + native）</summary>
    public IReadOnlyCollection<string> LoadedPluginNames => [.. _state.Plugins.AsDictionary().Keys];

    /// <summary>已加载的工作流插件名称</summary>
    public IReadOnlyCollection<string> LoadedWorkflowPluginNames =>
        _state.Plugins.ByKind.GetKeys(PluginKind.Workflow);
    /// <summary>已加载的外部进程插件名称</summary>
    public IReadOnlyCollection<string> LoadedExternalPluginNames =>
        _state.Plugins.ByKind.GetKeys(PluginKind.External);
    /// <summary>已加载的 native DLL 插件名称</summary>
    public IReadOnlyCollection<string> LoadedNativePluginNames =>
        _state.Plugins.ByKind.GetKeys(PluginKind.Native);

    /// <summary>
    /// 构造插件管理器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="kernel">可选聊天客户端</param>
    /// <param name="loggerFactory">可选日志工厂</param>
    /// <param name="fileOperationService">可选文件操作服务</param>
    /// <param name="commandRegistry">可选命令注册表</param>
    /// <param name="logger">可选日志器</param>
    /// <param name="serviceProvider">可选服务提供者（用于按需获取热重载、钩子注入器等）</param>
    /// <param name="telemetryService">可选遥测服务</param>
    /// <param name="approvalRegistry">可选插件审批注册表（C4: 未审批插件拒绝加载+引导）；null 时跳过审批检查</param>
    public PluginManager(
        IFileSystem fs,
        IChatClient? kernel = null,
        ILoggerFactory? loggerFactory = null,
        IFileOperationService? fileOperationService = null,
        ICommandRegistry? commandRegistry = null,
        ILogger<PluginManager>? logger = null,
        IServiceProvider? serviceProvider = null,
        ITelemetryService? telemetryService = null,
        PluginApprovalRegistry? approvalRegistry = null)
        : base() {
        _deps = new PluginManagerDependencies {
            Fs = fs ?? throw new ArgumentNullException(nameof(fs)),
            Kernel = kernel,
            LoggerFactory = loggerFactory,
            FileOperationService = fileOperationService,
            CommandRegistry = commandRegistry,
            Logger = logger,
            ServiceProvider = serviceProvider,
            TelemetryService = telemetryService,
            ApprovalRegistry = approvalRegistry,
        };
        _state = new PluginManagerState {
            LifecycleTracker = new PluginLifecycleTracker(logger, ReportDiagnostic),
            DependencyGraph = new PluginDependencyGraph(),
        };
    }

    private IPluginHotReloader? HotReloader => _state.HotReloader ??= _deps.ServiceProvider?.GetService<IPluginHotReloader>();
    private IPluginCommandRegistry? CommandRegistry => _state.PluginCommandRegistry ??= _deps.ServiceProvider?.GetService<IPluginCommandRegistry>();
    private IPluginAgentLoader? PluginAgentLoader => _state.PluginAgentLoader ??= _deps.ServiceProvider?.GetService<IPluginAgentLoader>();

    #region Internal Workflow Plugin (AOT Compatible)

    /// <summary>
    /// 加载编译时已知的内部工作流插件（AOT兼容）— 通过 Actor mailbox 串行处理
    /// </summary>
    /// <typeparam name="TPlugin">工作流插件类型（须有无参构造）</typeparam>
    /// <param name="ct">取消令牌</param>
    /// <returns>工作流插件宿主</returns>
    public async Task<WorkflowPluginHost> LoadWorkflowPluginAsync<TPlugin>(CancellationToken ct = default) where TPlugin : class, IWorkflowPlugin, new() {
        ThrowIfDisposed();
        // RunContinuationsAsynchronously：Reply.SetResult 发生在 Actor 的 Handle 调用栈上，
        // 裸 TCS 会同步内联执行所有等待者续体（AskAwait → WhenAll → ConfigureAsync 后续 → 下一模块启动…），
        // 整条应用启动链被内联到 Consumer 栈上执行，mailbox 停止消费（dream/code-index Ask 10s 超时）。
        var tcs = new TaskCompletionSource<WorkflowPluginHost>(TaskCreationOptions.RunContinuationsAsynchronously);
        Tell(new LoadWorkflowCmd(() => new TPlugin(), tcs, ct));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    private void EnsureWorkflowLoadAllowed(string pluginName) {
        CheckNotDuplicateLoad(pluginName);
        CheckNotBlacklisted(pluginName);
        // C4: 审批检查 — 未审批插件拒绝加载+引导
        CheckPluginApproval(pluginName, "WF-LOAD");
    }

    private async Task<InvalidOperationException> CreateWorkflowLoadFailureAsync(
        WorkflowPluginHost host, IWorkflowPlugin plugin, string errorMessage, bool unload) {
        TransitionFiberTo(plugin, PluginFiberState.Failed);
        if (unload) await host.UnloadAsync().ConfigureAwait(false);
        await host.DisposeAsync().ConfigureAwait(false);
        RecordPluginMetrics("workflow", "load", false);
        return new InvalidOperationException(errorMessage);
    }

    private async Task<InvalidOperationException?> ValidateWorkflowContractAsync(WorkflowPluginHost host, IWorkflowPlugin plugin) {
        if (plugin is not WorkflowPluginBase contractPlugin) return null;
        var contract = contractPlugin.ValidateUnloadContract();
        if (contract.IsValid) return null;

        contractPlugin.Fiber.TransitionTo(PluginFiberState.Failed);
        await host.UnloadAsync().ConfigureAwait(false);
        await host.DisposeAsync().ConfigureAwait(false);
        RecordPluginMetrics("workflow", "load", false);
        return new InvalidOperationException(PluginErrors.ContractViolation(plugin.Name, contract.Reason ?? "未知"));
    }

    /// <summary>
    /// 加载工作流插件核心逻辑 — 全流程:检查重复/黑名单 → 转换 Fiber → LoadAsync → InitializeAsync → 契约校验 → 注册
    /// <para>拆自 <see cref="LoadWorkflowPluginAsync{TPlugin}"/> Actor mailbox 处理,行为不变</para>
    /// <para>internal 暴露用于确定性全流程 mock 测试(不依赖 Actor mailbox/时序)</para>
    /// </summary>
    internal async Task<WorkflowPluginHost> LoadWorkflowPluginCoreAsync(IWorkflowPlugin plugin, CancellationToken ct) {
        var pluginName = plugin.Name;

        await using var span = _deps.TelemetryService?.StartSpan("plugin.load.workflow", TelemetrySpanKind.Server);
        span?.SetTag("plugin", pluginName);
        try {
            EnsureWorkflowLoadAllowed(pluginName);

            _deps.Logger?.LogInformation("正在加载内置工作流插件: {PluginName}", pluginName);

            TransitionFiberTo(plugin, PluginFiberState.Activating);

            var host = new WorkflowPluginHost(plugin, _deps.Kernel, _deps.LoggerFactory, _deps.FileOperationService, _deps.CommandRegistry, _deps.Logger, _deps.ServiceProvider);

            var loadResult = await host.LoadAsync(ct).ConfigureAwait(false);
            if (!loadResult.Success) {
                throw await CreateWorkflowLoadFailureAsync(host, plugin,
                    PluginErrors.LoadFailed(pluginName, loadResult.ErrorMessage ?? "未知"), unload: false).ConfigureAwait(false);
            }

            var initResult = await host.InitializeAsync(ct).ConfigureAwait(false);
            if (!initResult.Success) {
                throw await CreateWorkflowLoadFailureAsync(host, plugin,
                    PluginErrors.InitializeFailed(pluginName, initResult.ErrorMessage ?? "未知"), unload: true).ConfigureAwait(false);
            }

            var contractError = await ValidateWorkflowContractAsync(host, plugin).ConfigureAwait(false);
            if (contractError is not null) throw contractError;

            if (!_state.Plugins.TryAdd(pluginName, host)) {
                throw await CreateWorkflowLoadFailureAsync(host, plugin,
                    PluginErrors.AlreadyLoaded(pluginName), unload: true).ConfigureAwait(false);
            }

            var undoChain = new List<Action>();

            PluginLoaded?.Invoke(this, pluginName);

            if (plugin is IPluginAgentProvider agentProvider && PluginAgentLoader is not null) {
                var undo = PluginAgentLoader.LoadFromPlugin(pluginName, agentProvider);
                undoChain.Add(undo);
            }

            RegisterLoadedWorkflowPlugin(pluginName, plugin, host, undoChain);
            DeclarePluginDependencies(pluginName, plugin as IPluginDependencies);

            _deps.Logger?.LogInformation("内置工作流插件加载成功: {PluginName}", pluginName);
            RecordPluginMetrics("workflow", "load", true);
            return host;
        } catch (Exception ex) when (ex is not InvalidOperationException) {
            if (plugin is WorkflowPluginBase wpbEx) {
                wpbEx.Fiber.TryTransitionTo(PluginFiberState.Failed);
            }
            RecordPluginMetrics("workflow", "load", false);
            throw;
        }
    }

    /// <summary>
    /// 检查插件是否已加载,已加载则抛 AlreadyLoaded
    /// <para>拆自 <see cref="LoadWorkflowPluginCoreAsync"/>,行为不变</para>
    /// <para>同步状态查询,可确定性测试(不依赖 IO/异步)</para>
    /// </summary>
    internal void CheckNotDuplicateLoad(string pluginName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginName);
        if (_state.Plugins.ContainsKey(pluginName)) {
            RecordPluginMetrics("workflow", "load", false);
            throw new InvalidOperationException(PluginErrors.AlreadyLoaded(pluginName));
        }
    }

    /// <summary>
    /// 检查插件是否在黑名单中,在则抛 Blacklisted
    /// <para>拆自 <see cref="LoadWorkflowPluginCoreAsync"/>,行为不变</para>
    /// <para>同步状态查询,可确定性测试:配合 <see cref="AddToBlacklistForTest"/> 验证</para>
    /// </summary>
    internal void CheckNotBlacklisted(string pluginName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginName);
        if (Volatile.Read(ref _state.BlacklistedPlugins).Contains(pluginName)) {
            RecordPluginMetrics("workflow", "load", false);
            throw new InvalidOperationException(PluginErrors.Blacklisted(pluginName));
        }
    }

    /// <summary>
    /// C4: 审批检查 — 未审批插件拒绝加载+引导（AGENTS.md 规则9: 拒绝必须带怎么做）
    /// <para>对齐 DynamicPluginRegistry.RunPlugin 审批模式: PendingRequestFor + ApprovalState.Pending → throw</para>
    /// <para>approvalRegistry 为 null 时跳过(向后兼容);审批通过(Approved)或无请求时不拦截</para>
    /// </summary>
    /// <param name="pluginName">插件名称</param>
    /// <param name="tag">错误码前缀(如 EXT-LOAD / NATIVE-LOAD / WF-LOAD)</param>
    internal void CheckPluginApproval(string pluginName, string tag) {
        if (_deps.ApprovalRegistry is null) return;
        if (_deps.ApprovalRegistry.TryGetPendingRequestFor(PluginId.From(pluginName), out var pending)) {
            throw new InvalidOperationException(
                $"[{tag}-PENDING-APPROVAL] 插件 {pluginName} 有待审批请求 {pending.RequestId}，"
                + $"请先审批: 调用 PluginApprovalRegistry.Approve({pending.RequestId}) 批准,"
                + $"或 PluginApprovalRegistry.Decline({pending.RequestId}) 拒绝。"
                + $"审批原因: {pending.Reason}");
        }
    }

    /// <summary>
    /// 转换插件 Fiber 状态(仅 WorkflowPluginBase 有效,其他类型 no-op)
    /// <para>拆自 <see cref="LoadWorkflowPluginCoreAsync"/>,行为不变</para>
    /// <para>同步状态操作,可确定性测试(不依赖 IO/异步)</para>
    /// </summary>
    internal static void TransitionFiberTo(IWorkflowPlugin plugin, PluginFiberState state) {
        if (plugin is WorkflowPluginBase wpb) {
            wpb.Fiber.TransitionTo(state);
        }
    }

    /// <summary>
    /// 声明插件依赖到依赖图(null 则 no-op)
    /// <para>拆自 <see cref="LoadWorkflowPluginCoreAsync"/>,行为不变</para>
    /// <para>同步状态操作,可确定性测试(不依赖 IO/异步)</para>
    /// </summary>
    internal void DeclarePluginDependencies(string pluginName, IPluginDependencies? deps) {
        if (deps is null) return;
        foreach (var dep in deps.Dependencies) {
            _state.DependencyGraph.DeclarePluginDependency(pluginName, dep);
        }
    }

    /// <summary>
    /// 注册已加载工作流插件 — 撤销链 + 加载顺序 + 资源 ObjectId + Fiber 转 Active
    /// <para>拆自 <see cref="LoadWorkflowPluginCoreAsync"/>,行为不变</para>
    /// <para>同步状态操作(含 host.Context?.GetUndoChain()/GetAsyncUndoChain() 快照),可确定性测试</para>
    /// </summary>
    internal void RegisterLoadedWorkflowPlugin(string pluginName, IWorkflowPlugin plugin, WorkflowPluginHost host, List<Action> undoChain) {
        if (host.Context?.GetUndoChain() is { Count: > 0 } syncChain) {
            undoChain.AddRange(syncChain.Select(undo => (Action)undo));
        }
        _state.LifecycleTracker.RegisterUndoChain(pluginName, undoChain, host.Context?.GetAsyncUndoChain().ToList());
        _state.LifecycleTracker.AddToLoadOrder(pluginName);

        if (plugin is WorkflowPluginBase pluginBase) {
            RecordPluginResourceIds(pluginName, pluginBase.Resources.Select(r => r.ObjectId));
            pluginBase.Fiber.TransitionTo(PluginFiberState.Active);
        }
    }

    /// <summary>
    /// 获取工作流插件宿主
    /// </summary>
    /// <param name="pluginName">插件名称</param>
    /// <returns>插件宿主，未加载返回 null</returns>
    public WorkflowPluginHost? GetWorkflowPlugin(string pluginName) {
        ThrowIfDisposed();
        return _state.Plugins.TryGetValue(pluginName, out var host) && host is WorkflowPluginHost workflowHost
            ? workflowHost
            : null;
    }

    /// <summary>
    /// 获取工作流插件实例（按指定类型转换）
    /// </summary>
    /// <typeparam name="T">目标插件类型</typeparam>
    /// <param name="pluginName">插件名称</param>
    /// <returns>插件实例，未加载或类型不匹配返回 null</returns>
    public T? GetWorkflowPlugin<T>(string pluginName) where T : class, IWorkflowPlugin {
        ThrowIfDisposed();
        return _state.Plugins.TryGetValue(pluginName, out var host) && host is WorkflowPluginHost workflowHost
            ? workflowHost.Plugin as T
            : null;
    }

    #endregion

    #region External Process Plugin (AOT Compatible)

    /// <summary>
    /// 加载外部 exe 进程插件（AOT兼容，通过 stdio 通信）— 通过 Actor mailbox 串行处理
    /// </summary>
    /// <param name="exePath">可执行文件路径</param>
    /// <param name="pluginName">插件名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>外部插件宿主</returns>
    public async Task<ExternalPluginHost> LoadExternalPluginAsync(
        string exePath,
        string pluginName,
        CancellationToken ct = default) {
        ThrowIfDisposed();
        var tcs = new TaskCompletionSource<ExternalPluginHost>(TaskCreationOptions.RunContinuationsAsynchronously);
        Tell(new LoadExternalCmd(exePath, pluginName, tcs, ct));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    #region Native DLL Plugin (AOT Compatible, ADR 0099)

    /// <summary>
    /// 加载 native DLL 插件 — 通过 Actor mailbox 串行处理
    /// </summary>
    public async Task<NativePluginHost> LoadNativePluginAsync(
        string dllPath,
        string pluginName,
        string? configJson = null,
        CancellationToken ct = default) {
        ThrowIfDisposed();
        var tcs = new TaskCompletionSource<NativePluginHost>(TaskCreationOptions.RunContinuationsAsynchronously);
        Tell(new LoadNativeCmd(dllPath, pluginName, configJson, tcs, ct));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    private async Task<NativePluginHost> LoadNativePluginCoreAsync(
        string dllPath,
        string pluginName,
        string? configJson,
        CancellationToken ct) {
        await using var span = _deps.TelemetryService?.StartSpan("plugin.load.native", TelemetrySpanKind.Server);
        span?.SetTag("plugin", pluginName);
        try {
            if (_state.Plugins.ContainsKey(pluginName)) {
                RecordPluginMetrics("native", "load", false);
                throw new InvalidOperationException(PluginErrors.AlreadyLoaded(pluginName));
            }

            if (Volatile.Read(ref _state.BlacklistedPlugins).Contains(pluginName)) {
                RecordPluginMetrics("native", "load", false);
                throw new InvalidOperationException(PluginErrors.Blacklisted(pluginName));
            }

            // C4: 审批检查 — 未审批插件拒绝加载+引导
            CheckPluginApproval(pluginName, "NATIVE-LOAD");

            var host = new NativePluginHost(dllPath, pluginName, _deps.Fs, _deps.Logger);
            var loadResult = host.Load(configJson);
            if (!loadResult.IsSuccess) {
                RecordPluginMetrics("native", "load", false);
                throw new InvalidOperationException($"[NATIVE-LOAD-FAIL] 插件 {pluginName} 加载失败: {loadResult.ErrorMessage}");
            }

            if (!_state.Plugins.TryAdd(pluginName, host)) {
                await host.UnloadAsync().ConfigureAwait(false);
                RecordPluginMetrics("native", "load", false);
                throw new InvalidOperationException(PluginErrors.AlreadyLoaded(pluginName));
            }

            _state.LifecycleTracker.AddToLoadOrder(pluginName);
            RecordPluginMetrics("native", "load", true);
            _deps.Logger?.LogInformation("Native 插件 {PluginName} 已加载", pluginName);
            PluginLoaded?.Invoke(this, pluginName);
            return host;
        } catch (Exception ex) when (ex is not InvalidOperationException) {
            RecordPluginMetrics("native", "load", false);
            _deps.Logger?.LogError(ex, "加载 native 插件 {PluginName} 失败", pluginName);
            throw;
        }
    }

    /// <summary>
    /// 获取 native DLL 插件宿主
    /// </summary>
    /// <param name="pluginName">插件名称</param>
    /// <returns>插件宿主，未加载返回 null</returns>
    public NativePluginHost? GetNativePlugin(string pluginName) {
        return _state.Plugins.TryGetValue(pluginName, out var host) && host is NativePluginHost nativeHost
            ? nativeHost
            : null;
    }

    #endregion

    private async Task<ExternalPluginHost> LoadExternalPluginCoreAsync(
        string exePath,
        string pluginName,
        CancellationToken ct) {
        await using var span = _deps.TelemetryService?.StartSpan("plugin.load.external", TelemetrySpanKind.Server);
        span?.SetTag("plugin", pluginName);
        try {
            if (_state.Plugins.ContainsKey(pluginName)) {
                RecordPluginMetrics("external", "load", false);
                throw new InvalidOperationException(PluginErrors.AlreadyLoaded(pluginName));
            }

            if (Volatile.Read(ref _state.BlacklistedPlugins).Contains(pluginName)) {
                RecordPluginMetrics("external", "load", false);
                throw new InvalidOperationException(PluginErrors.Blacklisted(pluginName));
            }

            // C4: 审批检查 — 未审批插件拒绝加载+引导（AGENTS.md 规则9）
            CheckPluginApproval(pluginName, "EXT-LOAD");

            if (!_deps.Fs.FileExists(exePath)) {
                RecordPluginMetrics("external", "load", false);
                throw new FileNotFoundException(PluginErrors.ExternalExeNotFound(exePath), exePath);
            }

            var process = StartExternalProcess(exePath, pluginName);

            var host = new ExternalPluginHost(pluginName, process, FilePath.From(exePath), _deps.Logger);

            if (!_state.Plugins.TryAdd(pluginName, host)) {
                await host.DisposeAsync().ConfigureAwait(false);
                RecordPluginMetrics("external", "load", false);
                throw new InvalidOperationException(PluginErrors.AlreadyLoaded(pluginName));
            }

            _deps.Logger?.LogInformation("外部插件加载成功: {PluginName} (PID: {ProcessId})", pluginName, process.Id);
            RecordPluginMetrics("external", "load", true);
            return host;
        } catch (Exception ex) when (ex is not InvalidOperationException and not FileNotFoundException) {
            RecordPluginMetrics("external", "load", false);
            throw;
        }
    }

    private Process StartExternalProcess(string exePath, string pluginName) {
        _deps.Logger?.LogInformation("正在加载外部插件: {PluginName} 从 {ExePath}", pluginName, exePath);

        var utf8NoBom = new UTF8Encoding(false);
        var startInfo = new ProcessStartInfo {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = utf8NoBom,
            StandardErrorEncoding = utf8NoBom,
            StandardInputEncoding = utf8NoBom,
        };

        var process = new Process { StartInfo = startInfo };
        process.ErrorDataReceived += (sender, e) => {
            if (!string.IsNullOrEmpty(e.Data)) {
                _deps.Logger?.LogWarning("外部插件 {PluginName} stderr: {Data}", pluginName, e.Data);
            }
        };

        bool started;
        try { started = process.Start(); } catch (Exception) { process.Dispose(); throw; }

        if (!started) {
            process.Dispose();
            RecordPluginMetrics("external", "load", false);
            throw new InvalidOperationException(PluginErrors.ExternalProcessStartFailed(exePath));
        }

        process.BeginErrorReadLine();
        return process;
    }

    /// <summary>
    /// 获取外部插件宿主
    /// </summary>
    /// <param name="pluginName">插件名称</param>
    /// <returns>插件宿主，未加载返回 null</returns>
    public ExternalPluginHost? GetExternalPlugin(string pluginName) {
        ThrowIfDisposed();
        return _state.Plugins.TryGetValue(pluginName, out var host) && host is ExternalPluginHost externalHost
            ? externalHost
            : null;
    }

    #endregion
}

#pragma warning restore JCC9102
