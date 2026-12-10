namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具内容
/// </summary>
public class ToolContent {
    /// <summary>获取内容类型。</summary>
    [JsonPropertyName("type")]
    [JsonConverter(typeof(ToolContentTypeJsonConverter))]
    public ToolContentType Type { get; init; } = ToolContentType.Text;

    /// <summary>获取文本内容。</summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }

    /// <summary>获取二进制数据（Base64）。</summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Data { get; init; }

    /// <summary>获取 MIME 类型。</summary>
    [JsonPropertyName("mimeType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MimeType { get; init; }
}
