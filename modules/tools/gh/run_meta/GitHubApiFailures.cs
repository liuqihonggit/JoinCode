namespace McpToolDispatch;

/// <summary>
/// GitHub API 失败的瞬态归类 — 轮询器 / 等待类工具错误出口 / 前置解析共用的唯一判据（DSG064 D1）。
/// <para>
/// 归类表：传输层失败（<c>StatusCode==0</c>）/ <c>408</c> / <c>425</c> / <c>5xx</c> → 瞬态 EF005；
/// <c>429</c> 或带限流特征的 <c>403</c> → 限流 EF006；<c>401</c> / 非限流 <c>403</c> / <c>404</c> / <c>422</c> → 终态。
/// </para>
/// </summary>
internal static class GitHubApiFailures {
    /// <summary>是否上游暂时不可用（传输层失败 / 请求超时类状态码 / 5xx）。</summary>
    internal static bool IsTransientStatus(int statusCode)
        => statusCode == 0 || statusCode is 408 or 425 || statusCode is >= 500 and < 600;

    /// <summary>
    /// 是否限流 — <c>429</c>，或 <c>403</c> 且响应带限流特征（真实客户端已把限流 403 归一为 429；
    /// 这里兼容测试替身 / 旧客户端直接透传 403 的情形，只认 GitHub 限流文案）。
    /// </summary>
    internal static bool IsRateLimited(GitHubApiResponse response) {
        if (response.StatusCode == 429) return true;
        if (response.StatusCode != 403) return false;
        return ContainsRateLimitSignal(response.Error) || ContainsRateLimitSignal(response.Body);
    }

    /// <summary>是否瞬态可重试（含限流）。</summary>
    internal static bool IsTransientResponse(GitHubApiResponse response)
        => IsTransientStatus(response.StatusCode) || IsRateLimited(response);

    /// <summary>把失败响应映射为结构化错误码；终态失败返回 null（不附加错误码）。</summary>
    internal static ToolErrorCode? ErrorCodeFor(GitHubApiResponse response)
        => IsRateLimited(response) ? ToolErrorCode.UpstreamRateLimited
            : IsTransientStatus(response.StatusCode) ? ToolErrorCode.UpstreamTransient
            : null;

    private static bool ContainsRateLimitSignal(string? text)
        => !string.IsNullOrEmpty(text) && text.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
}