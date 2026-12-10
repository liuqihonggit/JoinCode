namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook单元格类型扩展方法 — 委托给源码生成器自动生成的 NotebookCellTypeExtensions
/// </summary>
public static class NotebookCellTypeHelper {
    /// <summary>
    /// 获取单元格类型字符串
    /// </summary>
    public static string ToCellTypeString(this NotebookCellType cellType) {
        return NotebookCellTypeExtensions.ToValue(cellType) ?? cellType.ToString().ToLowerInvariant();
    }
}
