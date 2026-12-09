namespace NativeTui.Core.Markdown;

/// <summary>列表 — Ordered + Start（有序起始编号）；无序 "- " 前缀，有序 "N. " 前缀，2 空格/层缩进。</summary>
public sealed record MarkdownList(bool Ordered, int Start, IReadOnlyList<MarkdownListItem> Items) : MarkdownBlock;
