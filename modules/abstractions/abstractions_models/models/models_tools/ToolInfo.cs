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

    /// <summary>
    /// 执行位记号（control / sync / bounded / backend）—— "前台要不要等"这一维度的取值（ADR 0220）。
    /// <para>与 <c>ToolExecutionClass</c> 同源，但以字符串暴露：该字段会出现在宿主/GUI/审计的 JSON 里，
    /// 枚举值跨进程改名会破坏读方。空值表示调用方未接执行语义注册表（旧构造点）。</para>
    /// </summary>
    [JsonPropertyName("execution")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Execution { get; init; }

    /// <summary>
    /// 面向模型/用户的完整执行位说明（含预算），与 <see cref="Execution"/> 同源。
    /// <para><see cref="Execution"/> 是稳定的机器记号；本字段是可读文案，供 GUI、/tools 与 MCP 描述直接使用。</para>
    /// </summary>
    [JsonPropertyName("executionLabel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExecutionLabel { get; init; }

    /// <summary>
    /// 托管重试语义的可读说明（DSG064）— 与描述尾部 <c>重试：</c> 行同源。
    /// <para>显式声明 <c>retry: transient</c> 的工具为「瞬态失败自动重试（最多 N 次，任务保持运行，无需重发）」；
    /// 其余工具为「不自动重试」（不让模型猜）。</para>
    /// </summary>
    [JsonPropertyName("retryLabel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetryLabel { get; init; }
}
