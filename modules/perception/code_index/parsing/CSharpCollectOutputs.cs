namespace JoinCode.CodeIndex.Ast;

/// <summary>AST 联合遍历的输出集合（可变累积）。</summary>
internal sealed record CSharpCollectOutputs(
    List<CallEdge> Calls,
    List<DependencyEdge> Deps,
    Dictionary<string, HashSet<string>> TypeUsageMap);