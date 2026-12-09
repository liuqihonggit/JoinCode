namespace Core.Query.DToT;

/// <summary>节点类别。</summary>
internal enum DToTNodeKind {
    /// <summary>纯确定性工具节点，无 LLM。</summary>
    Deterministic,
    /// <summary>有界 LLM 调用节点。</summary>
    LlmBounded,
    /// <summary>唯一允许打断用户的节点。</summary>
    UserInteraction,
}
