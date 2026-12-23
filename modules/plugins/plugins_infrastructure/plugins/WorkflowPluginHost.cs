
namespace Core.Plugins;

/// <summary>
/// 工作流插件宿主 - 管理 IWorkflowPlugin 的生命周期和服务容器
/// </summary>
public sealed class WorkflowPluginHost : PluginResourceBase, IPluginHost {
    private readonly IServiceCollection _pluginServices;
    private ServiceProvider? _pluginServiceProvider;
    private readonly IServiceProvider? _rootServiceProvider;
    private readonly IWorkflowPlugin _plugin;
    private readonly ILogger? _logger;
    private readonly ICommandRegistry? _sharedCommandRegistry;

    /// <summary>插件名称</summary>
    public string PluginName => _plugin.Name;
    /// <summary>插件版本</summary>
    public string Version => _plugin.Version;
    /// <summary>工作流插件实例</summary>
    public IWorkflowPlugin Plugin => _plugin;
    /// <summary>插件类型 — 工作流插件</summary>
    public PluginKind PluginType => PluginKind.Workflow;

    /// <summary>LoadAsync 构造的 PluginContext — PluginManager 用于收集异步撤销链</summary>
    internal PluginContext? Context { get; private set; }

    /// <summary>
    /// 构造工作流插件宿主
    /// </summary>
    /// <param name="plugin">工作流插件实例</param>
    /// <param name="kernel">可选聊天客户端</param>
    /// <param name="loggerFactory">可选日志工厂</param>
    /// <param name="fileOperationService">可选文件操作服务</param>
    /// <param name="commandRegistry">可选命令注册表</param>
    /// <param name="logger">可选日志器</param>
    /// <param name="rootServiceProvider">可选根服务提供者</param>
    public WorkflowPluginHost(
        IWorkflowPlugin plugin,
        IChatClient? kernel = null,
        ILoggerFactory? loggerFactory = null,
        IFileOperationService? fileOperationService = null,
        ICommandRegistry? commandRegistry = null,
        ILogger? logger = null,
        IServiceProvider? rootServiceProvider = null)
        : base(plugin.Name, PluginResourceKind.Hook, plugin.Name) {
        _plugin = plugin;
        _logger = logger;
        _sharedCommandRegistry = commandRegistry;
        _rootServiceProvider = rootServiceProvider;

        _pluginServices = new ServiceCollection();

        if (kernel is not null)
            _pluginServices.AddSingleton(kernel);
        if (loggerFactory is not null)
            _pluginServices.AddSingleton(loggerFactory);
        if (fileOperationService is not null)
            _pluginServices.AddSingleton(fileOperationService);
        if (commandRegistry is not null)
            _pluginServices.AddSingleton(commandRegistry);
    }

    /// <summary>
    /// 加载插件 - 构造 PluginContext 调用 LoadAsync(新签名,对齐 Cordis ctx)
    /// <para>旧插件通过 IWorkflowPlugin.LoadAsync 默认方法转调 Load(IServiceCollection) 兼容</para>
    /// </summary>
    public async Task<OperationResult> LoadAsync(CancellationToken cancellationToken = default) {
        EnsureAlive();

        try {
            _logger?.LogInformation("正在加载工作流插件: {PluginName} v{Version}", _plugin.Name, _plugin.Version);

            var ctx = new PluginContext(_plugin.Name, _pluginServices);
            Context = ctx;
            var result = await _plugin.LoadAsync(ctx, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                _logger?.LogError("插件 {PluginName} Load 失败: {Error}", _plugin.Name, result.ErrorMessage);
                return result;
            }

            // 构建插件服务容器
            _pluginServiceProvider = _pluginServices.BuildServiceProvider();

            _logger?.LogInformation("工作流插件 {PluginName} 服务注册完成", _plugin.Name);
            return OperationResult.Ok();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "加载工作流插件 {PluginName} 时发生异常", _plugin.Name);
            return OperationResult.Fail($"加载异常: {ex.Message}");
        }
    }

    /// <summary>
    /// 初始化插件 - 调用插件的 InitializeAsync 方法
    /// </summary>
    public async Task<OperationResult> InitializeAsync(CancellationToken cancellationToken = default) {
        EnsureAlive();

        if (_pluginServiceProvider == null) {
            return OperationResult.Fail("插件服务容器未构建，请先调用 Load()");
        }

        var effectiveServiceProvider = _rootServiceProvider ?? _pluginServiceProvider;

        try {
            _logger?.LogInformation("正在初始化工作流插件: {PluginName}", _plugin.Name);

            var result = await _plugin.InitializeAsync(effectiveServiceProvider, cancellationToken).ConfigureAwait(false);

            if (!result.Success) {
                _logger?.LogError("插件 {PluginName} Initialize 失败: {Error}", _plugin.Name, result.ErrorMessage);
                return result;
            }

            // 注册命令钩子 — 必须写入宿主共享注册表（TUI/CLI 命令分发读取同一实例），
// 插件容器内的 ICommandRegistry 若不存在则回退；hook 自身从插件容器解析 IDreamFeature 等实现。
            if (_plugin is ICommandRegistrationHook hook) {
                var registry = _sharedCommandRegistry ?? _pluginServiceProvider.GetService<ICommandRegistry>();
                if (registry != null) {
                    hook.RegisterCommands(registry, _pluginServiceProvider);
                    _logger?.LogInformation("插件 {PluginName} 已注册命令钩子", _plugin.Name);
                }
            }

            _logger?.LogInformation("工作流插件 {PluginName} 初始化完成", _plugin.Name);
            return OperationResult.Ok();
        } catch (OperationCanceledException) {
            throw;
        } catch (ObjectDisposedException ex) {
            // 退出竞态良性噪音（容器已释放，插件初始化无意义）→ Debug 静默，不打印堆栈给用户
            _logger?.LogDebug("初始化工作流插件 {PluginName} 跳过 — 退出竞态（容器已释放）: {Error}", _plugin.Name, ex.Message);
            return OperationResult.Fail($"初始化异常: {ex.Message}");
        } catch (Exception ex) {
            _logger?.LogError("初始化工作流插件 {PluginName} 时发生异常: {Error}", _plugin.Name, ex.Message);
            return OperationResult.Fail($"初始化异常: {ex.Message}");
        }
    }

    /// <summary>
    /// 卸载插件 — 撤销命令注册(可逆效应) + 释放插件容器
    /// </summary>
    public async Task<PluginUnloadResult> UnloadAsync() {
        EnsureAlive();

        try {
            _logger?.LogInformation("正在卸载工作流插件: {PluginName}", _plugin.Name);

            if (_plugin is ICommandRegistrationHook hook && _sharedCommandRegistry is not null) {
                try { hook.UnregisterCommands(_sharedCommandRegistry); } catch (Exception ex) { _logger?.LogWarning(ex, "插件 {PluginName} 命令撤销失败", _plugin.Name); }
            }

            var result = await _plugin.UnloadAsync().ConfigureAwait(false);

            await DisposePluginServicesAsync().ConfigureAwait(false);

            _logger?.LogInformation("工作流插件 {PluginName} 卸载完成", _plugin.Name);
            return result;
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "卸载工作流插件 {PluginName} 时发生异常", _plugin.Name);
            return PluginUnloadResult.AlcUnloadFailed(_plugin.Name, TimeSpan.Zero, $"卸载异常: {ex.Message}");
        }
    }

    /// <summary>
    /// 获取插件服务
    /// </summary>
    public T? GetService<T>() where T : class {
        return _pluginServiceProvider?.GetService<T>();
    }

    /// <summary>
    /// 获取插件服务（必需）
    /// </summary>
    public T GetRequiredService<T>() where T : class {
        if (_pluginServiceProvider == null) {
            throw new InvalidOperationException(PluginErrors.ServiceContainerNotBuilt(_plugin.Name));
        }
        return _pluginServiceProvider.GetRequiredService<T>();
    }

    /// <summary>
    /// 异步释放插件服务容器 — 容器内有仅实现 <c>IAsyncDisposable</c> 的服务（如 DreamFeature）时，
    /// 同步 <c>ServiceProvider.Dispose()</c> 会抛 <c>InvalidOperationException</c>，卸载因此失败。
    /// </summary>
    private async ValueTask DisposePluginServicesAsync() {
        if (_pluginServiceProvider is IAsyncDisposable asyncProvider) {
            await asyncProvider.DisposeAsync().ConfigureAwait(false);
        } else {
            _pluginServiceProvider?.Dispose();
        }
        _pluginServiceProvider = null;
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync() {
        await DisposePluginServicesAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 资源释放回调 — 释放插件实例和插件服务容器
    /// </summary>
    protected override void OnResourceDispose() {
        if (_plugin is IDisposable disposable) {
            disposable.Dispose();
        }

        if (_pluginServiceProvider is IDisposable spDisposable) {
            spDisposable.Dispose();
        }
        _pluginServiceProvider = null;
    }
}