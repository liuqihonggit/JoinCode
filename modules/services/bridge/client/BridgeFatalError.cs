namespace Core.Bridge;

/// <summary>
/// Bridge 致命错误 — 对齐 TS 端 BridgeFatalError
/// 不可重试的错误（如认证失败、环境不存在）
/// </summary>
public sealed partial class BridgeFatalError : Exception {
    /// <summary>HTTP 状态码</summary>
    public int? StatusCode { get; init; }

    /// <summary>错误类型</summary>
    public string? ErrorType { get; init; }

    /// <summary>
    /// 构造 Bridge 致命错误
    /// </summary>
    /// <param name="message">错误消息</param>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="errorType">错误类型</param>
    public BridgeFatalError(string message, int? statusCode = null, string? errorType = null)
        : base(message) {
        StatusCode = statusCode;
        ErrorType = errorType;
    }
}
