namespace JoinCode.Gui.WebHost;

/// <summary>模型发现请求（provider/baseURL/api/apiKey 均可省略，按已有配置补全）</summary>
internal sealed class DshModelDiscoveryRequest {
    /// <summary>供应商路由（如 deepseek/openai/anthropic）</summary>
    public string? Provider { get; set; }
    /// <summary>API 基地址（含或不含 /v1）</summary>
    [JsonPropertyName("baseURL")]
    public string? BaseUrl { get; set; }
    /// <summary>协议（openai-completions/openai-responses/anthropic-messages）</summary>
    public string? Api { get; set; }
    /// <summary>明文密钥（前端填写时优先于已存凭据）</summary>
    public string? ApiKey { get; set; }
}
