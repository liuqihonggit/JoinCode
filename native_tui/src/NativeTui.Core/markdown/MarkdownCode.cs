namespace NativeTui.Core.Markdown;

/// <summary>围栏/缩进代码块 — Language 原样保留（M7-5 高亮消费），Text 逐行原文不换行。</summary>
public sealed record MarkdownCode(string Language, string Text) : MarkdownBlock;
