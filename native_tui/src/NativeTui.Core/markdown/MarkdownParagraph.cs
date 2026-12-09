namespace NativeTui.Core.Markdown;

/// <summary>段落 — 行内段序列，布局期按宽度软换行。</summary>
public sealed record MarkdownParagraph(IReadOnlyList<MarkdownSegment> Segments) : MarkdownBlock;
