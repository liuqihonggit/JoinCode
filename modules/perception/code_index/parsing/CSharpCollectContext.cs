namespace JoinCode.CodeIndex.Ast;

/// <summary>联合 AST 遍历上下文 — 把 15 参递归方法收敛为 3 参（node + context + 递归态）。</summary>
internal sealed record CSharpCollectContext(
    CSharpCollectSymbols Symbols,
    CSharpCollectIndexes Indexes,
    CSharpCollectOutputs Outputs);