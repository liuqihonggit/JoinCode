namespace NativeTui.Core.Markdown;

/// <summary>
/// Markdown 行内语义样式（flags）— 投影期产物，主题/宽度无关：
/// Bold/Italic/Underline/Dim/Strikethrough 为修饰开关，Code/Link 为语义标签
/// （渲染期取色：Code → theme.Permission，对齐基准 codespan color('permission')）。
/// 嵌套强调（***x***）= flags 组合；块级样式（标题/引用）由布局层并入段 flags。
/// </summary>
[Flags]
public enum MarkdownStyle : ushort
{
    /// <summary>无样式。</summary>
    None = 0,

    /// <summary>粗体（基准 strong）。</summary>
    Bold = 1 << 0,

    /// <summary>斜体（基准 em / 引用内容）。</summary>
    Italic = 1 << 1,

    /// <summary>下划线（基准 h1）。</summary>
    Underline = 1 << 2,

    /// <summary>暗淡（引用条等）。</summary>
    Dim = 1 << 3,

    /// <summary>删除线。</summary>
    Strikethrough = 1 << 4,

    /// <summary>行内代码（渲染期 permission 色）。</summary>
    Code = 1 << 5,

    /// <summary>链接（首版无 OSC 8，纯文本降级；标签保留给后续超链接支持）。</summary>
    Link = 1 << 6,

    /// <summary>标题级别语义位（TASK426 — Typography.HeadingScale 开启时由 MarkdownLayout 追加，渲染期区分 H1..H4+）。</summary>
    Heading1 = 1 << 7,

    /// <summary>H2 语义位。</summary>
    Heading2 = 1 << 8,

    /// <summary>H3 语义位。</summary>
    Heading3 = 1 << 9,

    /// <summary>H4 及更深标题语义位。</summary>
    Heading4 = 1 << 10,

    /// <summary>表格表头单元格语义位（TASK426 — 布局层叠加；渲染层经 BoldEmphasis 受控加粗，不改列宽/文本）。</summary>
    TableHeader = 1 << 11,

    /// <summary>围栏/缩进代码块正文行语义位（TASK426 — 布局层追加；渲染层保持旧纯文本基调，语法高亮前景由高亮覆写层保留）。</summary>
    CodeBlock = 1 << 12,
}
