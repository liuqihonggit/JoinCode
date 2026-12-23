namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 网页抓取失败分类 — 供供应商实现、回退链与工具诊断共同使用，让调用方按类别决定回退或向 LLM 暴露原因。
/// </summary>
public enum WebFetchFailureKind {
    /// <summary>未失败或未分类。</summary>
    None = 0,

    /// <summary>URL 无效（空、超长、非 HTTP/HTTPS 或携带凭据）。</summary>
    InvalidUrl,

    /// <summary>供应商不可用（缺少 API Key 或配置）。</summary>
    Unavailable,

    /// <summary>供应商鉴权失败。</summary>
    AuthFailed,

    /// <summary>供应商账号余额不足。</summary>
    InsufficientBalance,

    /// <summary>请求被供应商安全策略拒绝，不应绕过回退。</summary>
    PolicyBlocked,

    /// <summary>页面不存在或无法提取可用内容。</summary>
    NotFound,

    /// <summary>供应商限流。</summary>
    RateLimited,

    /// <summary>请求超时。</summary>
    Timeout,

    /// <summary>上游临时故障（可重试）。</summary>
    Transient,

    /// <summary>请求参数被供应商拒绝。</summary>
    InvalidRequest,

    /// <summary>供应商响应无法解析。</summary>
    InvalidResponse,

    /// <summary>供应商返回空内容。</summary>
    EmptyContent,

    /// <summary>其他未知失败。</summary>
    Unknown
}

/// <summary>
/// 网页抓取失败分类助手 — 统一 HTTP 状态码到 <see cref="WebFetchFailureKind"/> 的映射与可重试判定，
/// 供抓取供应商父类与本地抓取中间件共用，避免各自维护一份状态码规则。
/// </summary>
public static class WebFetchFailureClassifier {
    /// <summary>
    /// 将 HTTP 状态码映射为失败分类。
    /// </summary>
    /// <param name="statusCode">HTTP 状态码。</param>
    /// <returns>失败分类。</returns>
    public static WebFetchFailureKind FromHttpStatus(int statusCode) => statusCode switch {
        400 => WebFetchFailureKind.InvalidRequest,
        401 => WebFetchFailureKind.AuthFailed,
        402 => WebFetchFailureKind.InsufficientBalance,
        403 => WebFetchFailureKind.PolicyBlocked,
        404 => WebFetchFailureKind.NotFound,
        408 => WebFetchFailureKind.Timeout,
        429 => WebFetchFailureKind.RateLimited,
        >= 500 => WebFetchFailureKind.Transient,
        _ => WebFetchFailureKind.Unknown
    };

    /// <summary>
    /// 判断失败分类是否可重试（限流、超时、上游临时故障）。
    /// </summary>
    /// <param name="kind">失败分类。</param>
    /// <returns>true 表示可重试。</returns>
    public static bool IsRetryable(WebFetchFailureKind kind)
        => kind is WebFetchFailureKind.RateLimited or WebFetchFailureKind.Timeout or WebFetchFailureKind.Transient;
}