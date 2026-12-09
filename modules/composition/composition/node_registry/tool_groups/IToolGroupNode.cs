namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 工具组节点 — 一个节点 = 一个独立工具 exe 组（<c>jcc-tool-&lt;组&gt;.exe</c>）。
/// <para>
/// TASK100 S6：<c>resources/tools/cli_groups.yaml</c> 里的 13 个组（含 388 个不经宿主的隔离工具）
/// 此前是「全量可见」：首轮提示词无条件列出全部组，<c>jcc tool tree/find/help/call</c> 也一律放行。
/// 于是 profile 能关掉宿主的 368 个工具（S4 收尾），却关不掉另外 388 个 —— 而后者对模型同样可见，
/// 因为提示词就是它们的唯一入口（模型靠 bash 调 <c>jcc tool call</c> 使用）。
/// </para>
/// <para>
/// 契约复用 <c>capability</c>：「存在即提供，不互斥，可任意组合」。组与能力在此结构同构 ——
/// 都不需要顺序，只需要回答「在不在」。因此不新增契约值，新增的是消费点 <c>tool-groups</c>。
/// </para>
/// </summary>
public interface IToolGroupNode : INode {
    /// <summary>组摘要（诊断用；工具清单的唯一来源仍是 <c>resources/tools/cli_groups.yaml</c>）。</summary>
    string Summary { get; }
}
