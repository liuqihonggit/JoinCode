namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 服务类型枚举
/// [EnumValue] 特性由 EnumMetadataGenerator 自动生成 LspServerTypeEnumConstants + LspServerTypeExtensions
/// </summary>
public enum LspServerType {
    /// <summary>C# 语言服务器</summary>
    [EnumValue("csharp")] CSharp,

    /// <summary>TypeScript 语言服务器</summary>
    [EnumValue("typescript")] TypeScript,

    /// <summary>Python 语言服务器</summary>
    [EnumValue("python")] Python,

    /// <summary>Rust 语言服务器</summary>
    [EnumValue("rust")] Rust,

    /// <summary>Go 语言服务器</summary>
    [EnumValue("go")] Go,

    /// <summary>Java 语言服务器</summary>
    [EnumValue("java")] Java,

    /// <summary>C++ 语言服务器</summary>
    [EnumValue("cpp")] Cpp,

    /// <summary>通用语言服务器</summary>
    [EnumValue("generic")] Generic
}
