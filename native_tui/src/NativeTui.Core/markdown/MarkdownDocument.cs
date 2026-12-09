namespace NativeTui.Core.Markdown;

/// <summary>Markdown 文档根 — 顶层块序列；顶层块间空 1 行（对齐基准 Box gap 视觉主路径）。</summary>
public sealed record MarkdownDocument(IReadOnlyList<MarkdownBlock> Blocks);
