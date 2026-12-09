namespace Core.Query.DToT;

/// <summary>转移边。</summary>
/// <param name="When">可判定谓词。</param>
/// <param name="To">目标节点 id 或保留字。</param>
internal sealed record DToTTransition(DToTPredicate When, string To);
