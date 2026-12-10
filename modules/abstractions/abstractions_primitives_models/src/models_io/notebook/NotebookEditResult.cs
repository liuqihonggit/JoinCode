namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook编辑结果
/// </summary>
public sealed record NotebookEditResult {
    /// <summary>获取是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误消息。</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>获取 Notebook 文档。</summary>
    public NotebookDocument? Notebook { get; init; }
    /// <summary>获取受影响的单元格索引。</summary>
    public int? AffectedCellIndex { get; init; }

    /// <summary>获取 Notebook，操作失败时抛出异常</summary>
    public NotebookDocument GetNotebook() =>
        Notebook ?? throw new InvalidOperationException("Notebook is not available. Check Success before calling this method.");
}
