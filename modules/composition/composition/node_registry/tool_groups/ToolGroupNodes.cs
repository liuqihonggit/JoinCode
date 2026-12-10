namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 工具组装配入口 — 只保留 profile 消费点 ID。
/// <para>
/// ID 清单与启停判定住在 <see cref="ToolGroupDeclaration"/>（抽象层）：提示词层看不到装配层，
/// 若把 ID 写在这里，提示词就只能靠 <c>cli_groups.yaml</c> 全量渲染，profile 门禁在提示词侧失效。
/// 节点实例由 <c>resources/composition/services/composition.yaml</c> 声明（ADR 0180），不在此手写。
/// </para>
/// </summary>
public static class ToolGroupNodes {
    /// <summary>工具组在 profile 中的消费点 ID（contract: capability）。</summary>
    public const string ConsumerId = ToolGroupDeclaration.ConsumerId;
}
