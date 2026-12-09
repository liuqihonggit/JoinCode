namespace Core.Configuration;

/// <summary>
/// MCP 服务器配置 — 对齐 TS 版 McpServerConfig
/// </summary>
public sealed class McpServerSettings {
    /// <summary>服务器类型（stdio/sse/http）</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>启动命令（stdio 类型时使用）</summary>
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    /// <summary>启动命令参数列表</summary>
    [JsonPropertyName("args")]
    public List<string> Args { get; init; } = [];

    /// <summary>HTTP/SSE 端点 URL</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    /// <summary>环境变量注入</summary>
    [JsonPropertyName("env")]
    public Dictionary<string, string> Env { get; init; } = [];

    /// <summary>HTTP 请求头注入</summary>
    [JsonPropertyName("headers")]
    public Dictionary<string, string> Headers { get; init; } = [];
}
