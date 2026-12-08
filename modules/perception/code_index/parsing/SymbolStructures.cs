namespace JoinCode.CodeIndex.Ast;

/// <summary>单遍历构建的符号结构集合 — 替代 6 次独立 BuildXxx 遍历</summary>
internal sealed record SymbolStructures(
    HashSet<string> ClassNameSet,
    HashSet<string> InterfaceNameSet,
    List<MethodLookupEntry> MethodLookup,
    Dictionary<string, string> ExtensionMethodMap,
    SymbolIndex SymbolIndex,
    Dictionary<string, string> TypeFqnMap);
