namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook单元格
/// </summary>
public sealed record NotebookCell {
    /// <summary>获取单元格标识。</summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    /// <summary>获取单元格类型（code/markdown/raw）。</summary>
    [JsonPropertyName("cell_type")]
    public string CellType { get; init; } = NotebookCellType.Code.ToValue();

    /// <summary>获取源代码行列表。</summary>
    [JsonPropertyName("source")]
    public List<string> Source { get; init; } = new();

    /// <summary>获取单元格元数据。</summary>
    [JsonPropertyName("metadata")]
    public Dictionary<string, JsonElement> Metadata { get; init; } = new();

    /// <summary>获取输出列表（仅 code 单元格有效）。</summary>
    [JsonPropertyName("outputs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<NotebookOutput>? Outputs { get; init; }

    /// <summary>获取执行计数（仅 code 单元格有效）。</summary>
    [JsonPropertyName("execution_count")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExecutionCount { get; init; }

    /// <summary>获取源代码文本（合并所有行）。</summary>
    [JsonIgnore]
    public string SourceText => string.Join("", Source);

    /// <summary>获取单元格类型枚举。</summary>
    [JsonIgnore]
    public NotebookCellType Type {
        get {
            var lower = CellType.ToLowerInvariant();
            if (string.Equals(lower, NotebookCellType.Markdown.ToValue(), StringComparison.Ordinal))
                return NotebookCellType.Markdown;
            if (string.Equals(lower, NotebookCellType.Raw.ToValue(), StringComparison.Ordinal))
                return NotebookCellType.Raw;
            return NotebookCellType.Code;
        }
    }
}
