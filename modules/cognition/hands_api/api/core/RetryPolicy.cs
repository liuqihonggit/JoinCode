namespace Services.Api;

/// <summary>
/// 重试策略配置
/// </summary>
public sealed record RetryPolicyOptions {
    /// <summary>
    /// 最大重试次数
    /// </summary>
    public int MaxRetryCount { get; init; } = RetryPolicyData.Default.DefaultProfile.MaxRetryCount;

    /// <summary>
    /// 初始退避延迟
    /// </summary>
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromMilliseconds(RetryPolicyData.Default.DefaultProfile.InitialDelayMs);

    /// <summary>
    /// 最大退避延迟
    /// </summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromMilliseconds(RetryPolicyData.Default.DefaultProfile.MaxDelayMs);

    /// <summary>
    /// 退避乘数（指数退避）
    /// </summary>
    public double BackoffMultiplier { get; init; } = RetryPolicyData.Default.DefaultProfile.BackoffMultiplier;

    /// <summary>
    /// 是否启用抖动
    /// </summary>
    public bool EnableJitter { get; init; } = RetryPolicyData.Default.DefaultProfile.EnableJitter;

    /// <summary>
    /// 抖动因子 (0-1)
    /// </summary>
    public double JitterFactor { get; init; } = RetryPolicyData.Default.DefaultProfile.JitterFactor;

    /// <summary>
    /// 可重试的 HTTP 状态码
    /// </summary>
    public IReadOnlySet<int> RetryableStatusCodes { get; init; } = RetryPolicyData.Default.RetryableStatusCodes;

    /// <summary>
    /// 可重试的异常类型
    /// </summary>
    public IReadOnlySet<Type> RetryableExceptions { get; init; } = RetryPolicyData.Default.RetryableExceptionTypes;

    /// <summary>
    /// 创建默认配置
    /// </summary>
    public static RetryPolicyOptions Default => new();

    private static RetryPolicyOptions FromProfile(RetryProfileData profile) => new() {
        MaxRetryCount = profile.MaxRetryCount,
        InitialDelay = TimeSpan.FromMilliseconds(profile.InitialDelayMs),
        MaxDelay = TimeSpan.FromMilliseconds(profile.MaxDelayMs),
        BackoffMultiplier = profile.BackoffMultiplier,
        EnableJitter = profile.EnableJitter,
        JitterFactor = profile.JitterFactor
    };

    /// <summary>
    /// 创建激进重试配置（更多重试次数）
    /// </summary>
    public static RetryPolicyOptions Aggressive => FromProfile(RetryPolicyData.Default.AggressiveProfile);

    /// <summary>
    /// 创建保守重试配置（较少重试次数）
    /// </summary>
    public static RetryPolicyOptions Conservative => FromProfile(RetryPolicyData.Default.ConservativeProfile);

    /// <summary>
    /// DI 构造函数 — 从 ApiSettings 映射
    /// </summary>
    /// <param name="settings">API 设置选项；为 null 时使用默认值</param>
    public RetryPolicyOptions(IOptions<ApiSettings>? settings = null) {
        if (settings?.Value is { } s) {
            MaxRetryCount = s.MaxRetryCount;
            InitialDelay = TimeSpan.FromMilliseconds(s.InitialDelayMs);
            MaxDelay = TimeSpan.FromMilliseconds(s.MaxDelayMs);
            BackoffMultiplier = s.BackoffMultiplier;
            EnableJitter = s.EnableJitter;
            JitterFactor = s.JitterFactor;
        }
    }
}

/// <summary>
/// 重试策略执行器
/// </summary>
public sealed partial class RetryPolicy : ServiceEntity {
    private static readonly IRetryPredicate[] DefaultPredicates = [
        new CustomPredicateRetryPredicate(),
        new ExceptionTypeRetryPredicate(),
        new ApiExceptionRetryPredicate()
    ];

    private readonly RetryPolicyOptions _options;
    private readonly Random _random;
    private readonly IRetryPredicate[] _predicates;

    /// <summary>
    /// 构造 RetryPolicy
    /// </summary>
    /// <param name="options">重试策略配置；为 null 时使用默认配置</param>
    public RetryPolicy(RetryPolicyOptions? options = null) : this(options, DefaultPredicates) {
    }

    internal RetryPolicy(RetryPolicyOptions? options, IRetryPredicate[] predicates) {
        _options = options ?? RetryPolicyOptions.Default;
        _random = new Random();
        _predicates = predicates;
    }

    /// <summary>
    /// 执行带重试的异步操作
    /// </summary>
    /// <typeparam name="T">操作返回类型</typeparam>
    /// <param name="operation">待执行的异步操作</param>
    /// <param name="isRetryable">自定义异常可重试判定；为 null 时使用默认规则</param>
    /// <param name="onRetry">每次重试前的回调（重试次数、延迟、异常）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>操作成功执行后的返回值</returns>
    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<Exception, bool>? isRetryable = null,
        Action<int, TimeSpan, Exception>? onRetry = null,
        CancellationToken cancellationToken = default) {
        var attempt = 0;
        Exception? lastException = null;

        while (attempt <= _options.MaxRetryCount) {
            cancellationToken.ThrowIfCancellationRequested();

            try {
                return await operation(cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) when (ShouldRetry(ex, isRetryable)) {
                lastException = ex;
                attempt++;

                if (attempt > _options.MaxRetryCount) {
                    break;
                }

                var delay = CalculateDelay(attempt);
                onRetry?.Invoke(attempt, delay, ex);

                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new RetryExhaustedException(
            $"操作在 {_options.MaxRetryCount} 次重试后仍然失败",
            lastException ?? throw new InvalidOperationException("No exception after retries."));
    }

    /// <summary>
    /// 执行带重试的异步操作（无返回值）
    /// </summary>
    /// <param name="operation">待执行的异步操作</param>
    /// <param name="isRetryable">自定义异常可重试判定；为 null 时使用默认规则</param>
    /// <param name="onRetry">每次重试前的回调（重试次数、延迟、异常）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>表示异步操作完成的任务</returns>
    public async Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        Func<Exception, bool>? isRetryable = null,
        Action<int, TimeSpan, Exception>? onRetry = null,
        CancellationToken cancellationToken = default) {
        await ExecuteAsync(
            async ct => {
                await operation(ct).ConfigureAwait(false);
                return true;
            },
            isRetryable,
            onRetry,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 计算退避延迟
    /// </summary>
    private TimeSpan CalculateDelay(int attempt) {
        var exponentialDelay = _options.InitialDelay *
            Math.Pow(_options.BackoffMultiplier, attempt - 1);

        var delay = TimeSpan.FromMilliseconds(
            Math.Min(exponentialDelay.TotalMilliseconds, _options.MaxDelay.TotalMilliseconds));

        if (_options.EnableJitter) {
            var jitter = delay.TotalMilliseconds * _options.JitterFactor * (_random.NextDouble() * 2 - 1);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds + jitter);
        }

        return delay;
    }

    /// <summary>
    /// 按有序判定链判断异常是否可重试：custom-predicate → exception-type → api-exception。
    /// </summary>
    private bool ShouldRetry(Exception ex, Func<Exception, bool>? customPredicate) {
        var context = new RetryPredicateContext(ex, _options, customPredicate);
        foreach (var predicate in _predicates) {
            if (predicate.IsRetryable(context)) {
                return true;
            }
        }
        return false;
    }
}

/// <summary>
/// 重试耗尽异常
/// </summary>
public sealed class RetryExhaustedException : WorkflowException {
    /// <summary>
    /// 创建 RetryExhaustedException
    /// </summary>
    /// <param name="message">异常消息</param>
    /// <param name="innerException">引发重试耗尽的内部异常</param>
    public RetryExhaustedException(string message, Exception innerException)
        : base(message, innerException, errorCode: global::JoinCode.Abstractions.Exceptions.ErrorCode.ApiRetryExhausted.ToValue(), category: ErrorCategory.Api) {
    }
}