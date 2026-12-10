namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook 编辑模式枚举 — 替代 NotebookToolHandlers 中的 "replace"/"insert"/"delete" 硬编码字符串
/// </summary>
public enum NotebookEditMode {
    [EnumValue("replace")] Replace = 0,
    [EnumValue("insert")] Insert = 1,
    [EnumValue("delete")] Delete = 2
}
