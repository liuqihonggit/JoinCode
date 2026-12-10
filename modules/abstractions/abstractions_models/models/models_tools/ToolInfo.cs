namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具信息
/// </summary>
public class ToolInfo {
    /// <summary>获取工具名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>获取工具描述。</summary>
    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    /// <summary>获取输入参数模式。</summary>
    [JsonPropertyName("inputSchema")]
    public ToolSchema InputSchema { get; init; } = new();

    /// <summary>获取工具注解。</summary>
    [JsonPropertyName("annotations")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolAnnotations? Annotations { get; init; }

    /// <summary>获取工具分类。</summary>
    [JsonPropertyName("category")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }

    /// <summary>获取工具组名。</summary>
    [JsonPropertyName("groupName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupName { get; init; }
}
