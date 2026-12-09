namespace NativeTui.Core.Markdown;

/// <summary>标题（Level 1-6）— 渲染样式按级别：h1 加粗+斜体+下划线，h2+ 仅加粗（基准 formatToken）。</summary>
public sealed record MarkdownHeading(int Level, IReadOnlyList<MarkdownSegment> Segments) : MarkdownBlock;
