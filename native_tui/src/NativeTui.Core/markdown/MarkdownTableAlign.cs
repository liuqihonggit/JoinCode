namespace NativeTui.Core.Markdown;

/// <summary>表格列对齐（TASK069-M4 — GFM 表格分隔行语义：`:--` 左 / `:-:` 居中 / `--:` 右；
/// 对齐基准 MarkdownTable.tsx:217「Headers always centered; data uses table alignment」）。</summary>
public enum MarkdownTableAlign
{
    /// <summary>未指定（按左对齐渲染 — GFM 缺省）。</summary>
    None = 0,

    /// <summary>左对齐。</summary>
    Left,

    /// <summary>居中。</summary>
    Center,

    /// <summary>右对齐。</summary>
    Right,
}
