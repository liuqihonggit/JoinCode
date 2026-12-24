namespace Core.Hooks.Lifecycle;

/// <summary>
/// Post-sampling 回调管理器实现 — 管理和触发 IPostSamplingCallback 集合。
/// 启用 MemoryWiring 子开关时在 FireAsync/EnsureAutoRegistered 首次触发从 DI 枚举全部 IPostSamplingCallback 自动注册。
/// </summary>
public sealed partial class PostSamplingCallbackManager : ServiceEntity, IPostSamplingCallbackManager {
    private readonly List<IPostSamplingCallback> _callbacks = [];
    private readonly ILogger<PostSamplingCallbackManager>? _logger;
    private readonly IServiceProvider? _serviceProvider;
    private int _autoRegisterAttempted;

    /// <summary>
    /// 构造 Post-sampling 回调管理器
    /// </summary>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="serviceProvider">可选 DI 容器（用于自动枚举并注册回调）</param>
    public PostSamplingCallbackManager(ILogger<PostSamplingCallbackManager>? logger = null, IServiceProvider? serviceProvider = null) {
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// 已注册回调数量（启动诊断与真机验收观测点）
    /// </summary>
    public int RegisteredCount => _callbacks.Count;

    /// <summary>
    /// 从 DI 容器自动注册全部 IPostSamplingCallback（受 MemoryWiring + MemoryWiringPostSampling 开关控制，幂等）
    /// </summary>
    public void EnsureAutoRegistered() {
        if (!JccFeatureFlags.MemoryWiringEnabled || !JccFeatureFlags.MemoryWiringPostSamplingEnabled) return;
        if (_serviceProvider is null) return;
        if (Interlocked.Exchange(ref _autoRegisterAttempted, 1) != 0) return;

        var callbacks = _serviceProvider.GetServices<IPostSamplingCallback>();
        foreach (var callback in callbacks) {
            Register(callback);
        }
        _logger?.LogInformation("[MEMORY-WIRING] 自动注册 PostSampling 回调 {Count} 个", _callbacks.Count);
    }

    /// <summary>
    /// 注册一个 Post-sampling 回调
    /// </summary>
    public void Register(IPostSamplingCallback callback) {
        ArgumentNullException.ThrowIfNull(callback);
        if (_callbacks.Contains(callback)) return;
        _callbacks.Add(callback);
    }

    /// <summary>
    /// 触发所有已注册回调的 Post-sampling 事件 — 单个回调异常不会中断其他回调
    /// </summary>
    public async Task FireAsync(PostSamplingContext context) {
        EnsureAutoRegistered();
        if (_callbacks.Count == 0) return;

        var tasks = _callbacks.Select(async callback => {
            try {
                await callback.OnPostSamplingAsync(context).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "PostSampling 回调 {CallbackType} 执行失败", callback.GetType().Name);
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}