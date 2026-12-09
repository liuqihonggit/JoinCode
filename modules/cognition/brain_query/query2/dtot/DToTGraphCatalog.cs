namespace Core.Query.DToT;

/// <summary>图定义 + 换向门策略 + 词表 + 文案的加载结果。</summary>
/// <param name="Graph">状态机图。</param>
/// <param name="Policy">L2 换向门策略。</param>
/// <param name="Keywords">确定性词表（任务语义/检索/意图解析）。</param>
/// <param name="Texts">用户可见文案。</param>
internal sealed record DToTGraphCatalog(
    DToTGraph Graph,
    DToTPolicy Policy,
    DToTKeywordCatalog Keywords,
    DToTTextCatalog Texts);
