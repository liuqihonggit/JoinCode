namespace Core.Query.DToT;

/// <summary>状态机节点定义 — 本体里的一个节点：id + 类别 + 行为 + 事实契约 + 转移。</summary>
/// <param name="Id">节点 id（图内唯一，也是快照里的当前节点）。</param>
/// <param name="Kind">节点类别（确定性 / 有界 LLM / 唯一允许打断用户）。</param>
/// <param name="Handler">行为实现名，对应 <see cref="DToTNodeHandlers"/> 注册表；状态机只按它派发。</param>
/// <param name="Tools">声明使用的工具（供预算/审计读，不参与派发）。</param>
/// <param name="ToolMode">工具并行模式，可为空。</param>
/// <param name="TimeoutMs">节点级超时（毫秒），可为空。</param>
/// <param name="Prompt">有界 LLM 节点的提示词名，可为空。</param>
/// <param name="MaxTokens">有界 LLM 节点的 token 上限，可为空。</param>
/// <param name="Inputs">读取的事实。</param>
/// <param name="Outputs">写出的事实。</param>
/// <param name="Transitions">按序求值的转移。</param>
internal sealed record DToTNode(
    string Id,
    DToTNodeKind Kind,
    string Handler,
    IReadOnlyList<string> Tools,
    string? ToolMode,
    int? TimeoutMs,
    string? Prompt,
    int? MaxTokens,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<DToTTransition> Transitions);
