namespace NativeTui.Core.Markdown;

/// <summary>引用块 — 子块递归，布局期每行加 ▎ dim 前缀 + 内容叠斜体（基准 blockquote）。</summary>
public sealed record MarkdownQuote(IReadOnlyList<MarkdownBlock> Children) : MarkdownBlock;
