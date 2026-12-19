namespace Services.Api;

/// <summary>重试判定上下文。</summary>
internal sealed class RetryPredicateContext {
    /// <summary>构造重试判定上下文。</summary>
    /// <param name="exception">捕获的异常。</param>
    /// <param name="options">重试策略配置。</param>
    /// <param name="customPredicate">调用方自定义异常可重试判定。</param>
    public RetryPredicateContext(Exception exception, RetryPolicyOptions options, Func<Exception, bool>? customPredicate) {
        Exception = exception;
        Options = options;
        CustomPredicate = customPredicate;
    }

    /// <summary>捕获的异常。</summary>
    public Exception Exception { get; }
    /// <summary>重试策略配置。</summary>
    public RetryPolicyOptions Options { get; }
    /// <summary>调用方自定义异常可重试判定。</summary>
    public Func<Exception, bool>? CustomPredicate { get; }
}

/// <summary>有序重试判定器 — 命中即返回可重试，顺序即优先级。</summary>
internal interface IRetryPredicate {
    /// <summary>判定器 id。</summary>
    string Id { get; }

    /// <summary>判断异常是否可重试。</summary>
    /// <param name="context">判定上下文。</param>
    bool IsRetryable(RetryPredicateContext context);
}

/// <summary>1. 调用方自定义谓词优先。</summary>
internal sealed class CustomPredicateRetryPredicate : IRetryPredicate {
    /// <inheritdoc/>
    public string Id => "custom-predicate";

    /// <inheritdoc/>
    public bool IsRetryable(RetryPredicateContext context) => context.CustomPredicate?.Invoke(context.Exception) == true;
}

/// <summary>2. 配置的异常类型白名单（支持自定义异常类型）。</summary>
internal sealed class ExceptionTypeRetryPredicate : IRetryPredicate {
    /// <inheritdoc/>
    public string Id => "exception-type";

    /// <inheritdoc/>
    public bool IsRetryable(RetryPredicateContext context) {
        var ex = context.Exception;
        if (ex is HttpRequestException or TaskCanceledException or TimeoutException or IOException)
            return true;

        foreach (var retryableType in context.Options.RetryableExceptions) {
            if (retryableType == typeof(HttpRequestException) && ex is HttpRequestException) return true;
            if (retryableType == typeof(TaskCanceledException) && ex is TaskCanceledException) return true;
            if (retryableType == typeof(TimeoutException) && ex is TimeoutException) return true;
            if (retryableType == typeof(IOException) && ex is IOException) return true;
            if (retryableType.IsInstanceOfType(ex)) return true;
        }

        return false;
    }
}

/// <summary>3. ApiException 自带 IsRetryable 标记。</summary>
internal sealed class ApiExceptionRetryPredicate : IRetryPredicate {
    /// <inheritdoc/>
    public string Id => "api-exception";

    /// <inheritdoc/>
    public bool IsRetryable(RetryPredicateContext context)
        => context.Exception is ApiException apiEx && apiEx.IsRetryable;
}