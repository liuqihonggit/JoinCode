// LLM 共享 DTO — CodeLlm / MediaLlm 两个独立 exe 通过 <Compile Include> 链接同一份源码，
// 消除逐字重复（各自 exe 仍零依赖自包含，不引入项目引用）。
namespace JoinCode.CliNode.Llm;

internal sealed record LlmConfig(string Endpoint, string Model, string ApiKey);

internal sealed class SettingsDoc {
    public CurrentConfig? Current { get; set; }
    public Dictionary<string, VendorCfg>? Vendor { get; set; }
}
internal sealed class CurrentConfig {
    public string? Profile { get; set; }
}
internal sealed class VendorCfg {
    public string? Endpoint { get; set; }
    public string? Model { get; set; }
    public string? ApiKeyEnvVar { get; set; }
}

internal sealed class ChatRequest {
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<ChatMsg> Messages { get; set; } = [];
    [JsonPropertyName("temperature")] public float Temperature { get; set; } = 0.3f;
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; } = 4000;
}
internal sealed class ChatMsg {
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public object Content { get; set; } = "";
}
internal sealed class ChatResponse {
    [JsonPropertyName("choices")] public List<Choice>? Choices { get; set; }
    [JsonPropertyName("error")] public ErrorInfo? Error { get; set; }
}
internal sealed class Choice {
    [JsonPropertyName("message")] public ResponseMessage? Message { get; set; }
}
internal sealed class ResponseMessage {
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("content")] public string? Content { get; set; }
}
internal sealed class ErrorInfo {
    [JsonPropertyName("message")] public string? Message { get; set; }
}

/// <summary>content part（文本/图片 URL）。</summary>
internal sealed class ContentPart {
    [JsonPropertyName("type")] public string Type { get; set; } = "text";
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("image_url")] public ImageUrl? ImageUrl { get; set; }
}
internal sealed class ImageUrl {
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}