namespace Core.Query.DToT;

/// <summary>状态机图定义。</summary>
internal sealed record DToTGraph(
    string Id,
    int Version,
    string Entry,
    DToTBudget Budget,
    IReadOnlyDictionary<string, DToTNode> Nodes);
