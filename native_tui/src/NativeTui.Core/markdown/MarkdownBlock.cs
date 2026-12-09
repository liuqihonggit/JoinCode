namespace NativeTui.Core.Markdown;

/// <summary>
/// Markdown 块模型（抽象基类）— 投影器产出，布局器消费；
/// JSON 多态序列化（bridge 协议 assistant_message.markdown 字段，type discriminator 同 ADR 0141 风格）。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(MarkdownParagraph), "paragraph")]
[JsonDerivedType(typeof(MarkdownHeading), "heading")]
[JsonDerivedType(typeof(MarkdownCode), "code")]
[JsonDerivedType(typeof(MarkdownQuote), "quote")]
[JsonDerivedType(typeof(MarkdownList), "list")]
[JsonDerivedType(typeof(MarkdownRule), "rule")]
[JsonDerivedType(typeof(MarkdownTable), "table")]
public abstract record MarkdownBlock;
