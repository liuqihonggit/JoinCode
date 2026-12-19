namespace IO.ProcessService;

/// <summary>
/// GitHub API JSON 序列化上下文 — AOT 兼容
/// 仅注册 GitHubApiClient 所需的类型
/// </summary>
[JsonSerializable(typeof(GitHubErrorMessageDto))]
[JsonSerializable(typeof(GitHubErrorDetailDto))]
[JsonSerializable(typeof(RouteLatencyCacheDto))]
[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true)]
internal sealed partial class GitHubApiJsonContext : JsonSerializerContext;

/// <summary>GitHub API 错误响应体 — 提取 message + errors 数组</summary>
public sealed class GitHubErrorMessageDto {
    /// <summary>错误消息</summary>
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    /// <summary>详细错误列表（422 Validation Failed 时包含具体原因）</summary>
    [JsonPropertyName("errors")]
    public List<GitHubErrorDetailDto> Errors { get; set; } = [];
}

/// <summary>GitHub API 错误详情项 — errors 数组元素</summary>
public sealed class GitHubErrorDetailDto {
    /// <summary>错误详情消息</summary>
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    /// <summary>错误关联字段</summary>
    [JsonPropertyName("field")]
    public string? Field { get; set; }

    /// <summary>错误关联资源</summary>
    [JsonPropertyName("resource")]
    public string? Resource { get; set; }

    /// <summary>错误代码</summary>
    [JsonPropertyName("code")]
    public string? Code { get; set; }
}

/// <summary>路由实测延迟缓存（gh_cache/route_latency.json）— 跨进程复用，ADR 0230</summary>
public sealed class RouteLatencyCacheDto {
    /// <summary>参与探测的路由基地址（与当前路由池逐项一致才算命中）</summary>
    [JsonPropertyName("routes")]
    public string[] Routes { get; set; } = [];

    /// <summary>各路由实测往返毫秒，-1 表示未知/探测失败</summary>
    [JsonPropertyName("latencies_ms")]
    public long[] LatenciesMs { get; set; } = [];

    /// <summary>探测完成时刻（UTC）</summary>
    [JsonPropertyName("measured_at")]
    public DateTimeOffset MeasuredAt { get; set; }
}
