namespace NativeTui.Core.Markdown;

/// <summary>表格 — 单元格为段序列（保留行内样式）；列宽 = max(显示宽, 3)，"|" 竖线 + "---" 分隔行（基准 formatToken table）。
/// Aligns 为各列 GFM 对齐（null = 未提供，全部按左对齐；表头恒居中由布局层施加）。</summary>
public sealed record MarkdownTable(
    IReadOnlyList<IReadOnlyList<MarkdownSegment>> Headers,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownSegment>>> Rows,
    IReadOnlyList<MarkdownTableAlign>? Aligns = null) : MarkdownBlock;
