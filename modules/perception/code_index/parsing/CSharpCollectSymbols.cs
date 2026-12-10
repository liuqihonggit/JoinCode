namespace JoinCode.CodeIndex.Ast;

/// <summary>AST 联合遍历的符号/文件上下文（不变）。</summary>
internal sealed record CSharpCollectSymbols(
    string FilePath,
    string FileFqn,
    HashSet<string> ClassNameSet,
    HashSet<string> InterfaceNameSet,
    HashSet<string> InterfaceNames);