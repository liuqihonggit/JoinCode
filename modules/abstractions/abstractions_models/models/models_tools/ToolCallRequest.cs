namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具调用请求
/// </summary>
public class ToolCallRequest {
    /// <summary>获取或设置工具名称。</summary>
    [JsonPropertyName("toolName")]
    public ToolName ToolName { get; set; } = ToolName.Empty;

    /// <summary>获取或设置调用参数。</summary>
    [JsonPropertyName("arguments")]
    public Dictionary<string, JsonElement> Arguments { get; set; } = new();
}
