namespace Core.Query.DToT;

/// <summary>单条证据 — 每次转移必带，禁止「无证据转移」。</summary>
/// <param name="NodeId">产证节点。</param>
/// <param name="Source">来源：git / docs / memory / code / test。</param>
/// <param name="Query">实际执行的检索式（可复现）。</param>
/// <param name="HitCount">命中条数。</param>
/// <param name="TopRefs">前 N 条 文件:行号 / commit hash。</param>
internal sealed record EvidenceRecord(
    string NodeId,
    string Source,
    string Query,
    int HitCount,
    string[] TopRefs);
