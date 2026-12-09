namespace NativeTui.Core.Markdown;

/// <summary>一行内一段同样式文本 — Markdown 行模型的最小单元。
/// Url：链接段目标地址（DSG043 P1 — null=非链接段/旧引擎 JSON 无字段降级纯文本；
/// Link 样式段的渲染深链路注入依据，WhenWritingNull 旧 JSON 快照零破坏）。</summary>
public readonly record struct MarkdownSegment(string Text, MarkdownStyle Style,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url = null);
