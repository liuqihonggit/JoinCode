namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook单元格输出
/// </summary>
public sealed record NotebookOutput {
    /// <summary>获取输出类型。</summary>
    [JsonPropertyName("output_type")]
    public string OutputType { get; init; } = global::JoinCode.Abstractions.Models.Notebook.OutputType.Stream.ToValue();

    /// <summary>获取输出名称（stream 类型时为 stdout/stderr）。</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>获取输出文本行列表。</summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Text { get; init; }

    /// <summary>获取输出数据（MIME 类型到内容的映射）。</summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, JsonElement>? Data { get; init; }

    /// <summary>获取执行计数。</summary>
    [JsonPropertyName("execution_count")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExecutionCount { get; init; }

    /// <summary>获取错误名称（error 类型时有效）。</summary>
    [JsonPropertyName("ename")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorName { get; init; }

    /// <summary>获取错误值（error 类型时有效）。</summary>
    [JsonPropertyName("evalue")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorValue { get; init; }

    /// <summary>获取错误回溯信息行列表。</summary>
    [JsonPropertyName("traceback")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Traceback { get; init; }
}
