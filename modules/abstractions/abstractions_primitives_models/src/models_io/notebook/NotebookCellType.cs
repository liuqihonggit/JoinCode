namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook单元格类型
/// </summary>
public enum NotebookCellType {
    [EnumValue("code")] Code,
    [EnumValue("markdown")] Markdown,
    [EnumValue("raw")] Raw
}
