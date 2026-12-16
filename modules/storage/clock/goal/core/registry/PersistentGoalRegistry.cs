
namespace Core.Goal;

/// <summary>
/// 多目标注册表 — 管理多个 GoalEngine 实例，支持多 goal 并发和持久化恢复。
/// 对齐 PersistentDreamTaskRegistry 模式：内存缓存 + 持久化 + 启动恢复。
/// </summary>
public sealed partial class PersistentGoalRegistry : IGoalRegistry {
    private readonly ConcurrentDictionary<string, GoalEngine> _engines = new();
    private readonly IServiceProvider _serviceProvider;
    private readonly IGoalStateStore? _stateStore = null;
    private readonly ILogger<PersistentGoalRegistry>? _logger;
    private volatile string? _currentGoalId;
    private string? _sessionId;

    /// <summary>
    /// 构造 PersistentGoalRegistry — 注入服务提供器、可选状态存储与日志记录器
    /// </summary>
    /// <param name="serviceProvider">服务提供器，用于按需创建 GoalEngine 实例</param>
    /// <param name="stateStore">可选目标状态持久化存储</param>
    /// <param name="logger">可选日志记录器</param>
    public PersistentGoalRegistry(
        IServiceProvider serviceProvider,
        IGoalStateStore? stateStore = null,
        ILogger<PersistentGoalRegistry>? logger = null) {
        _serviceProvider = serviceProvider;
        _stateStore = stateStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public void SetSessionId(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        _sessionId = sessionId;
    }

    /// <inheritdoc />
    public IGoalEngine? CurrentEngine => _currentGoalId is not null && _engines.TryGetValue(_currentGoalId, out var e) ? e : null;

    /// <inheritdoc />
    public async Task<GoalState> StartAsync(string objective, List<string>? constraints = null, int? tokenBudget = null, CancellationToken cancellationToken = default) {
        var engine = CreateEngine();
        if (_sessionId is not null)
            engine.SetSessionId(_sessionId);
        var state = await engine.StartAsync(objective, constraints, tokenBudget, cancellationToken: cancellationToken).ConfigureAwait(false);

        _engines[state.GoalId] = engine;
        _currentGoalId = state.GoalId;


        _logger?.LogInformation("[PersistentGoalRegistry] 启动目标: {GoalId}", state.GoalId);
        return state;
    }

    /// <inheritdoc />

    public Task<IReadOnlyList<GoalState>> ListActiveGoalsAsync(CancellationToken cancellationToken = default) {
        return Task.FromResult<IReadOnlyList<GoalState>>(_engines.Values
            .Select(e => e.CurrentState)
            .OfType<GoalState>()
            .ToList());
    }

    /// <inheritdoc />
    public IGoalEngine? GetEngine(string goalId) {
        return _engines.TryGetValue(goalId, out var e) ? e : null;
    }

    /// <inheritdoc />
    public bool SetCurrent(string goalId) {
        if (!_engines.ContainsKey(goalId)) return false;
        _currentGoalId = goalId;
        return true;
    }

    /// <inheritdoc />
    public async Task RehydrateAllAsync(CancellationToken cancellationToken = default) {
        if (_stateStore is null || _sessionId is null) return;
        try {
            var activeGoals = await _stateStore.GetActiveGoalsAsync(_sessionId, cancellationToken).ConfigureAwait(false);
            if (activeGoals.Count == 0) return;

            foreach (var state in activeGoals) {
                if (_engines.ContainsKey(state.GoalId)) continue;
                var engine = CreateEngine();
                engine.SetSessionId(_sessionId);
                await engine.RehydrateAsync(cancellationToken, state.GoalId).ConfigureAwait(false);
                _engines[state.GoalId] = engine;
            }
            if (_currentGoalId is null) _currentGoalId = activeGoals[0].GoalId;

            _logger?.LogInformation("[PersistentGoalRegistry] 恢复 {Count} 个活跃目标", activeGoals.Count);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[PersistentGoalRegistry] 恢复目标失败");
        }
    }

    /// <inheritdoc />
    public async Task PauseAsync(CancellationToken cancellationToken = default) {
        if (CurrentEngine is { } engine)
            await engine.PauseAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ResumeAsync(CancellationToken cancellationToken = default) {
        if (CurrentEngine is { } engine)
            await engine.ResumeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ResetAsync(CancellationToken cancellationToken = default) {
        if (CurrentEngine is { } engine)
            await engine.ResetAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ClearAsync(CancellationToken cancellationToken = default) {
        if (CurrentEngine is not { } engine) return;
        await engine.ClearAsync(cancellationToken).ConfigureAwait(false);

        if (_currentGoalId is not null) {
            _engines.TryRemove(_currentGoalId, out _);
            _currentGoalId = _engines.Keys.FirstOrDefault();
        }
    }

    private GoalEngine CreateEngine() {
        var kernel = _serviceProvider.GetRequiredService<IChatClient>();
        var evaluator = _serviceProvider.GetRequiredService<IGoalEvaluator>();
        var heartbeat = _serviceProvider.GetRequiredService<IGoalHeartbeat>();
        var logger = _serviceProvider.GetService<ILogger<GoalEngine>>();
        var loggerFactory = _serviceProvider.GetService<ILoggerFactory>();
        var permissionManager = _serviceProvider.GetService<IToolPermissionManager>();
        var middlewares = _serviceProvider.GetService<IEnumerable<IGoalLifecycleMiddleware>>();
        var clock = _serviceProvider.GetService<IClockService>();
        var stateStore = _serviceProvider.GetService<IGoalStateStore>();
        return new GoalEngine(kernel, evaluator, logger, loggerFactory, permissionManager, middlewares, heartbeat, clock, _serviceProvider, stateStore);
    }
}