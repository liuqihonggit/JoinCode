namespace JoinCode.CodeIndex.Ast;

/// <summary>AST 联合遍历的索引映射（不变）。</summary>
internal sealed record CSharpCollectIndexes(
    Dictionary<string, string> VariableTypeMap,
    List<MethodLookupEntry> MethodLookup,
    SymbolIndex Symbols,
    Dictionary<string, string> ExtensionMethodMap,
    Dictionary<string, string> TypeFqnMap);