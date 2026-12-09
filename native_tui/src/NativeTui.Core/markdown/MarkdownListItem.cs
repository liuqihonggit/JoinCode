namespace NativeTui.Core.Markdown;

/// <summary>列表项 — 项内容为子块序列（通常一个段落，嵌套列表为其后子块）。</summary>
public sealed record MarkdownListItem(IReadOnlyList<MarkdownBlock> Children);
