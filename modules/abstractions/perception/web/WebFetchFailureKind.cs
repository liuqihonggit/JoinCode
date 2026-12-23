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