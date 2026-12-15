
namespace Core.Bridge;

/// <summary>
/// 轮询配置 - 控制轮询间隔、退避策略和超时
/// </summary>
public sealed partial class PollConfig {
    /// <summary>默认轮询间隔（毫秒）</summary>
    public static readonly int DefaultIntervalMs = FeatureFlagCatalog.GetInt("PollConfig.DefaultIntervalMs"); // yaml默认 100

    /// <summary>默认最大轮询间隔（毫秒）</summary>
    public static readonly int DefaultMaxIntervalMs = FeatureFlagCatalog.GetInt("PollConfig.DefaultMaxIntervalMs"); // yaml默认 30000

    /// <summary>默认退避倍数</summary>
    public static readonly double DefaultBackoffMultiplier = FeatureFlagCatalog.GetDouble("PollConfig.DefaultBackoffMultiplier"); // yaml默认 1.5

    /// <summary>默认抖动百分比</summary>
    public static readonly double DefaultJitterPercent = FeatureFlagCatalog.GetDouble("PollConfig.DefaultJitterPercent"); // yaml默认 0.1

    /// <summary>默认超时（毫秒）</summary>
    public static readonly int DefaultTimeoutMs = FeatureFlagCatalog.GetInt("PollConfig.DefaultTimeoutMs"); // yaml默认 30000

    /// <summary>轮询间隔（毫秒）</summary>
    [JsonPropertyName("intervalMs")]
    public int IntervalMs { get; init; } = DefaultIntervalMs;

    /// <summary>最大轮询间隔（毫秒）</summary>
    [JsonPropertyName("maxIntervalMs")]
    public int MaxIntervalMs { get; init; } = DefaultMaxIntervalMs;

    /// <summary>指数退避倍数</summary>
    [JsonPropertyName("backoffMultiplier")]
    public double BackoffMultiplier { get; init; } = DefaultBackoffMultiplier;

    /// <summary>抖动百分比（0.0 ~ 1.0），用于防止惊群效应</summary>
    [JsonPropertyName("jitterPercent")]
    public double JitterPercent { get; init; } = DefaultJitterPercent;

    /// <summary>单次轮询超时（毫秒）</summary>
    [JsonPropertyName("timeoutMs")]
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;
}

/// <summary>
/// 轮询配置管理器 - 管理动态轮询配置，支持指数退避和抖动
/// </summary>
public sealed partial class PollConfigManager : ServiceEntity, IDisposable {
    private readonly ILogger<PollConfigManager>? _logger;
    private volatile PollConfig _currentConfig;
    private int _consecutiveErrors;
    private bool _disposed;

    /// <summary>
    /// 构造轮询配置管理器
    /// </summary>
    /// <param name="initialConfig">初始配置，为 null 时使用默认配置</param>
    /// <param name="logger">可选日志记录器</param>
    public PollConfigManager(
        PollConfig? initialConfig = null,
        ILogger<PollConfigManager>? logger = null) {
        _logger = logger;
        _currentConfig = initialConfig ?? new PollConfig();
    }

    /// <summary>
    /// 获取当前轮询配置
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前配置快照</returns>
    public Task<PollConfig> GetCurrentConfigAsync(CancellationToken ct = default) {
        return Task.FromResult(_currentConfig);
    }

    /// <summary>
    /// 更新轮询配置
    /// </summary>
    /// <param name="newConfig">新配置</param>
    /// <param name="ct">取消令牌</param>
    public Task UpdateConfigAsync(PollConfig newConfig, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(newConfig);
        _currentConfig = newConfig;

        _logger?.LogInformation(
            "[PollConfigManager] 轮询配置已更新，间隔: {IntervalMs}ms，最大间隔: {MaxIntervalMs}ms",
            newConfig.IntervalMs, newConfig.MaxIntervalMs);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 计算下一次轮询间隔 - 应用指数退避和抖动
    /// </summary>
    /// <param name="hasError">上次轮询是否出错</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>下一次轮询间隔（毫秒）</returns>
    public Task<int> CalculateNextIntervalAsync(bool hasError, CancellationToken ct = default) {
        int errors;
        if (hasError) {
            errors = Interlocked.Increment(ref _consecutiveErrors);
        } else {
            Interlocked.Exchange(ref _consecutiveErrors, 0);
            errors = 0;
        }

        var config = _currentConfig;

        var baseInterval = config.IntervalMs * Math.Pow(config.BackoffMultiplier, errors);
        var clampedInterval = Math.Min(baseInterval, config.MaxIntervalMs);
        var jitterRange = config.JitterPercent;
        var jitterFactor = 1.0 + (Random.Shared.NextDouble() * 2.0 - 1.0) * jitterRange;
        var finalInterval = clampedInterval * jitterFactor;

        var result = (int)Math.Max(config.IntervalMs, Math.Round(finalInterval));

        _logger?.LogDebug(
            "[PollConfigManager] 计算下次轮询间隔: {IntervalMs}ms (连续错误: {Errors}, 退避倍数: {Multiplier})",
            result, errors, config.BackoffMultiplier);

        return Task.FromResult(result);
    }

    /// <summary>
    /// 重置为默认配置
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public Task ResetToDefaultAsync(CancellationToken ct = default) {
        _currentConfig = new PollConfig();
        Interlocked.Exchange(ref _consecutiveErrors, 0);

        _logger?.LogInformation("[PollConfigManager] 已重置为默认配置");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 释放资源 — 释放配置锁
    /// </summary>
    public override void Dispose() {
        if (_disposed) return;
        _disposed = true;
        base.Dispose();
    }
}