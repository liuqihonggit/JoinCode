namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook文档 (.ipynb 格式)
/// </summary>
public sealed record NotebookDocument {
    /// <summary>获取 nbformat 主版本号。</summary>
    [JsonPropertyName("nbformat")]
    public int NbFormat { get; init; } = 4;

    /// <summary>获取 nbformat 次版本号。</summary>
    [JsonPropertyName("nbformat_minor")]
    public int NbFormatMinor { get; init; } = 5;

    /// <summary>获取 Notebook 元数据。</summary>
    [JsonPropertyName("metadata")]
    public NotebookMetadata Metadata { get; init; } = new();

    /// <summary>获取单元格列表。</summary>
    [JsonPropertyName("cells")]
    public List<NotebookCell> Cells { get; init; } = new();

    /// <summary>获取单元格总数。</summary>
    [JsonIgnore]
    public int CellCount => Cells.Count;

    /// <summary>获取代码单元格数量。</summary>
    public int GetCodeCellCount() => Cells.Count(c => c.Type == NotebookCellType.Code);

    /// <summary>获取 Markdown 单元格数量。</summary>
    public int GetMarkdownCellCount() => Cells.Count(c => c.Type == NotebookCellType.Markdown);
}
