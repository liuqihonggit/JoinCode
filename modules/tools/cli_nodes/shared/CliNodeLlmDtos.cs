// 三个独立工具 exe（code/media/web）共享的二级 LLM 契约与 DTO。
// 通过 <Compile Include> 链接同一份源码，各 exe 仍保持零项目依赖的契约层引用。
namespace JoinCode.CliNode.Llm;

internal static class CliNodeLlmProtocols {
    public const string OpenAiCompatible = "openai-compatible";
    public const string Anthropic = "anthropic";
}

internal sealed record CliNodeLlmConfig(string Provider, string Protocol, string Endpoint, string Model, string ApiKey);

internal sealed class SettingsDoc {
    public CurrentConfig? Current { get; set; }
    public Dictionary<string, VendorCfg>? Vendor { get; set; }
}

internal sealed class CurrentConfig {
    public string? Profile { get; set; }
}

internal sealed class VendorCfg {
    public string? Provider { get; set; }
    public string? Protocol { get; set; }
    public string? Endpoint { get; set; }
    public string? Model { get; set; }
    public string? ApiKeyEnvVar { get; set; }
}

internal sealed class OpenAiChatRequest {
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<OpenAiChatMessage> Messages { get; set; } = [];
    [JsonPropertyName("temperature")] public float Temperature { get; set; } = 0.3f;
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; } = 4096;
}

internal sealed class OpenAiChatMessage {
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public object Content { get; set; } = "";
}

internal sealed class OpenAiChatResponse {
    [JsonPropertyName("choices")] public List<OpenAiChoice>? Choices { get; set; }
    [JsonPropertyName("error")] public ErrorInfo? Error { get; set; }
}

internal sealed class OpenAiChoice {
    [JsonPropertyName("message")] public OpenAiResponseMessage? Message { get; set; }
}

internal sealed class OpenAiResponseMessage {
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("content")] public string? Content { get; set; }
}

internal sealed class ErrorInfo {
    [JsonPropertyName("message")] public string? Message { get; set; }
}

internal sealed class OpenAiContentPart {
    [JsonPropertyName("type")] public string Type { get; set; } = "text";
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("image_url")] public OpenAiImageUrl? ImageUrl { get; set; }
}

internal sealed class OpenAiImageUrl {
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

internal sealed class AnthropicRequest {
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; } = 4096;
    [JsonPropertyName("temperature")] public float Temperature { get; set; } = 0.3f;
    [JsonPropertyName("system")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? System { get; set; }
    [JsonPropertyName("messages")] public List<AnthropicMessage> Messages { get; set; } = [];
}

internal sealed class AnthropicMessage {
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public object Content { get; set; } = "";
}

internal sealed class AnthropicContentBlock {
    [JsonPropertyName("type")] public string Type { get; set; } = "text";
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
    [JsonPropertyName("source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnthropicImageSource? Source { get; set; }
}

internal sealed class AnthropicImageSource {
    [JsonPropertyName("type")] public string Type { get; set; } = "base64";
    [JsonPropertyName("media_type")] public string MediaType { get; set; } = "";
    [JsonPropertyName("data")] public string Data { get; set; } = "";
}

internal sealed class AnthropicResponse {
    [JsonPropertyName("content")] public List<AnthropicContentBlock>? Content { get; set; }
    [JsonPropertyName("error")] public ErrorInfo? Error { get; set; }
}

[JsonSerializable(typeof(SettingsDoc))]
[JsonSerializable(typeof(VendorCfg))]
[JsonSerializable(typeof(OpenAiChatRequest))]
[JsonSerializable(typeof(OpenAiChatResponse))]
[JsonSerializable(typeof(OpenAiResponseMessage))]
[JsonSerializable(typeof(OpenAiContentPart))]
[JsonSerializable(typeof(OpenAiImageUrl))]
[JsonSerializable(typeof(List<OpenAiContentPart>))]
[JsonSerializable(typeof(object[]))]
[JsonSerializable(typeof(AnthropicRequest))]
[JsonSerializable(typeof(AnthropicMessage))]
[JsonSerializable(typeof(List<AnthropicMessage>))]
[JsonSerializable(typeof(AnthropicContentBlock))]
[JsonSerializable(typeof(List<AnthropicContentBlock>))]
[JsonSerializable(typeof(AnthropicImageSource))]
[JsonSerializable(typeof(AnthropicResponse))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
internal sealed partial class CliNodeLlmJsonContext : JsonSerializerContext;