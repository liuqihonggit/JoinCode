namespace JoinCode.Adapters;

/// <summary>
/// 会话轮次结果
/// </summary>
public sealed class SessionTurnResult {
    /// <summary>是否成功完成</summary>
    public bool Succeeded { get; init; }
    /// <summary>是否因超时而终止</summary>
    public bool TimedOut { get; init; }
    /// <summary>是否因用户取消而终止</summary>
    public bool WasCancelled { get; init; }
    /// <summary>超时毫秒数（仅 TimedOut 时有效）</summary>
    public int TimeoutMs { get; init; }
    /// <summary>错误消息（仅失败时有效）</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>原始异常（仅失败时有效）— vv099：保留类型信息供下游 ClassifyException 递归检查 InnerException</summary>
    public Exception? OriginalException { get; init; }
    /// <summary>错误代码（仅失败时有效）</summary>
    public string? ErrorCode { get; init; }
    /// <summary>错误是否可重试</summary>
    public bool IsRetryable { get; init; }
    /// <summary>响应文本（成功为完整响应，失败为部分响应）</summary>
    public string Response { get; init; } = string.Empty;
    /// <summary>请求时间戳</summary>
    public DateTime RequestTimestamp { get; init; }

    /// <summary>构造成功结果</summary>
    /// <param name="response">完整响应文本</param>
    /// <param name="requestTimestamp">请求时间戳</param>
    /// <returns>成功的会话轮次结果</returns>
    public static SessionTurnResult Success(string response, DateTime requestTimestamp) => new() {
        Succeeded = true,
        Response = response,
        RequestTimestamp = requestTimestamp
    };

    /// <summary>构造超时结果</summary>
    /// <param name="timeoutMs">超时毫秒数</param>
    /// <returns>超时的会话轮次结果</returns>
    public static SessionTurnResult Timeout(int timeoutMs) => new() {
        TimedOut = true,
        TimeoutMs = timeoutMs
    };

    /// <summary>构造取消结果</summary>
    /// <param name="partialResponse">取消前的部分响应文本</param>
    /// <returns>已取消的会话轮次结果</returns>
    public static SessionTurnResult FromCancellation(string partialResponse) => new() {
        WasCancelled = true,
        Response = partialResponse
    };

    /// <summary>构造错误结果</summary>
    /// <param name="errorMessage">错误消息</param>
    /// <param name="partialResponse">错误前的部分响应文本</param>
    /// <param name="errorCode">错误代码，可选</param>
    /// <param name="isRetryable">错误是否可重试，默认 false</param>
    /// <param name="originalException">原始异常，可选 — 保留类型信息供下游递归分类（vv099）</param>
    /// <returns>错误的会话轮次结果</returns>
    public static SessionTurnResult Error(string errorMessage, string partialResponse, string? errorCode = null, bool isRetryable = false, Exception? originalException = null) => new() {
        ErrorMessage = errorMessage,
        ErrorCode = errorCode,
        IsRetryable = isRetryable,
        Response = partialResponse,
        OriginalException = originalException
    };
}

/// <summary>
/// 会话级 SessionStart hook 标记（ADR 0165 / TASK135 B2）— 每查询独立 SessionController 时共享同一实例，
/// 保证 hook **每代**只跑一次；会话翻页（/clear、新会话、工具清空）换代后自动允许新代再跑一次。
/// </summary>
public sealed class SessionStartHookState : ISessionStartHookState {
    private string? _sessionId;
    private int _ran;

    /// <summary>取得本代 SessionStart 的执行权 — 同代只成功一次；sessionId 变化即换代，重置后允许再跑。</summary>
    /// <param name="sessionId">本回合所属会话代次。</param>
    /// <returns>true 表示调用方获得执行权（先置位，失败/取消不重试）。</returns>
    public bool TryBegin(SessionId sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);

        if (!string.Equals(Volatile.Read(ref _sessionId), sessionId.Value, StringComparison.Ordinal)) {
            // 换代：新代尚未跑过。旧代迟到的回合也会走到这里补跑一次 —— 代价是偶发多一次
            // SessionStart，远小于「新代完全不跑」的代价。
            Interlocked.Exchange(ref _sessionId, sessionId.Value);
            Interlocked.Exchange(ref _ran, 0);
        }

        return Interlocked.Exchange(ref _ran, 1) == 0;
    }

    /// <summary>标记该代已跑过 —— /clear 等显式执行过 SessionStart 的入口调用，
    /// 避免新代首个查询再跑一次 startup 版（hook 输出会被重复注入上下文）。</summary>
    /// <param name="sessionId">已跑过 hook 的会话代次。</param>
    public void MarkRan(SessionId sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);
        Interlocked.Exchange(ref _sessionId, sessionId.Value);
        Interlocked.Exchange(ref _ran, 1);
    }
}
