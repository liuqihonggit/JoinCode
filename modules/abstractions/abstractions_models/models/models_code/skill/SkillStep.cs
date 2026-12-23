namespace JoinCode.Abstractions.Models.Skill;

public sealed class SkillStep {
    /// <summary>获取步骤标识。</summary>
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>获取步骤类型。</summary>
    [JsonPropertyName("type")]
    [JsonConverter(typeof(SkillStepTypeConverter))]
    public required SkillStepType Type { get; init; }

    /// <summary>获取步骤描述。</summary>
    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    /// <summary>获取工具名称。</summary>
    [JsonPropertyName("tool")]
    public string? Tool { get; init; }

    /// <summary>获取结构化工具参数模板（值支持 {{变量}} 替换后按字符串安全序列化）。</summary>
    [JsonPropertyName("tool_arguments")]
    public Dictionary<string, string> ToolArguments { get; init; } = [];

    /// <summary>获取提示文本。</summary>
    [JsonPropertyName("prompt")]
    public string? Prompt { get; init; }

    /// <summary>获取条件表达式。</summary>
    [JsonPropertyName("condition")]
    public string? Condition { get; init; }

    /// <summary>获取循环配置。</summary>
    [JsonPropertyName("loop")]
    public LoopConfig? Loop { get; init; }

    /// <summary>获取下一步步骤标识。</summary>
    [JsonPropertyName("next")]
    public string? Next { get; init; }

    /// <summary>获取错误处理步骤标识。</summary>
    [JsonPropertyName("on_error")]
    public string? OnError { get; init; }

    /// <summary>获取分支步骤字典。</summary>
    [JsonPropertyName("branches")]
    public Dictionary<string, List<SkillStep>> Branches { get; init; } = [];

    /// <summary>获取步骤超时时间(秒)。</summary>
    [JsonPropertyName("timeout_seconds")]
    public int? TimeoutSeconds { get; init; }

    /// <summary>获取重试配置。</summary>
    [JsonPropertyName("retry")]
    public RetryConfig? Retry { get; init; }
}
