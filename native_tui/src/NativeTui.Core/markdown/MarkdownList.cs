namespace NativeTui.Core.Markdown;

/// <summary>列表 — Ordered + Start（有序起始编号）；无序 "- " 前缀，有序 "N. " 前缀，2 空格/层缩进；TASK418 任务列表项由项级 Checked/InProgress 决定复选框前缀。</summary>
public sealed record MarkdownList(bool Ordered, int Start, IReadOnlyList<MarkdownListItem> Items) : MarkdownBlock;
