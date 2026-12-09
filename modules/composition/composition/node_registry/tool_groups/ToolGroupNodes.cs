namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 工具组节点清单 — 只负责「有哪些节点实例」。
/// <para>
/// ID 清单与启停判定住在 <see cref="ToolGroupDeclaration"/>（抽象层）：提示词层看不到装配层，
/// 若把 ID 写在这里，提示词就只能靠 <c>cli_groups.yaml</c> 全量渲染，profile 门禁在提示词侧失效。
/// </para>
/// </summary>
public static class ToolGroupNodes {
    /// <summary>工具组在 profile 中的消费点 ID（contract: capability）。</summary>
    public const string ConsumerId = ToolGroupDeclaration.ConsumerId;

    /// <summary>全部工具组节点实例（顺序与 <see cref="ToolGroupDeclaration.AllNodeIds"/> 一致）。</summary>
    public static IReadOnlyList<IToolGroupNode> All { get; } = [
        new AgentToolGroupNode(),
        new CodeToolGroupNode(),
        new FileToolGroupNode(),
        new GitToolGroupNode(),
        new GithubToolGroupNode(),
        new McpToolGroupNode(),
        new MediaToolGroupNode(),
        new SearchToolGroupNode(),
        new ShellToolGroupNode(),
        new SlashToolGroupNode(),
        new SystemToolGroupNode(),
        new ToolsToolGroupNode(),
        new WebToolGroupNode()
    ];
}
