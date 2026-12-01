
namespace JoinCode.Abstractions.Models.Goal;

/// <summary>
/// 运行时图变更器 — 允许 Function 节点在执行时动态扩展 GoalGraph
/// </summary>
public interface IGoalGraphMutator {
    /// <summary>添加节点（换向门管控：必须先用 <see cref="BeginDirectionChange"/> 声明根因）。</summary>
    void AddNode(string nodeId, GoalNodePayload payload);

    /// <summary>添加边（换向门管控：必须先用 <see cref="BeginDirectionChange"/> 声明根因）。</summary>
    void AddEdge(string edgeId, string fromId, string toId, string? label = null);

    /// <summary>将节点入队（不改图，不受换向门约束）。</summary>
    void EnqueueNode(string nodeId);

    /// <summary>添加终止节点（换向门管控：必须先用 <see cref="BeginDirectionChange"/> 声明根因）。</summary>
    void AddEndNode(string nodeId);

    /// <summary>
    /// 声明本次换向的根因 artifact；同一节点执行内一次声明即可，后续 AddNode/AddEdge/AddEndNode 均被授权。
    /// </summary>
    /// <summary>声明换向 artifact（换向门管控：根因/理由/证据引用齐全，且必须有受阻证据才放行）。</summary>
    /// <param name="obstacle">受阻事实（同一 obstacle 需重复出现或本节点已失败重试）。</param>
    /// <param name="rootCause">根因。</param>
    /// <param name="whyNewDirectionAvoidsIt">新方向为何能绕开根因。</param>
    /// <param name="evidenceRefs">受阻证据引用（文件:行 / 失败节点 / 重试记录），不得为空。</param>
    void BeginDirectionChange(string obstacle, string rootCause, string whyNewDirectionAvoidsIt, IReadOnlyList<string> evidenceRefs);

    /// <summary>已记录的换向审计序列（本任务累计）。</summary>
    IReadOnlyList<DirectionChange> DirectionChanges { get; }

    /// <summary>计划内展开：添加节点（模板/子图展开，不是换向，不受门约束）。</summary>
    void AddPlannedNode(string nodeId, GoalNodePayload payload);

    /// <summary>计划内展开：添加边（不是换向，不受门约束）。</summary>
    void AddPlannedEdge(string edgeId, string fromId, string toId, string? label = null);

    /// <summary>计划内展开：添加终止节点（不是换向，不受门约束）。</summary>
    void AddPlannedEndNode(string nodeId);
}
