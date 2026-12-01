namespace JoinCode.Abstractions.Models.Goal;

/// <summary>
/// L2 换向 artifact — 放弃当前路径改走新方向前必须产出的根因分析（DSG055 §2.4）。
/// <para>
/// 换向门的三条硬规则：只允许发生在 DAG 节点边界；没有本 artifact 不放行；
/// 单任务次数上限（默认 3，来自 <c>resources/dtot/policy.yml</c>），超限终止循环转用户确认。
/// </para>
/// </summary>
/// <param name="NodeId">发起换向的节点。</param>
/// <param name="Obstacle">受阻事实（具体卡在哪里）。</param>
/// <param name="RootCause">解析出的根因；为空即门不放行。</param>
/// <param name="WhyNewDirectionAvoidsIt">为什么新方向能绕开该根因。</param>
/// <param name="ChangeIndex">本任务内的第几次换向（从 1 开始）。</param>
/// <param name="EvidenceRefs">受阻证据引用（文件:行 / 失败节点 / 重试记录）；为空即门不放行。</param>
public sealed record DirectionChange(
    string NodeId,
    string Obstacle,
    string RootCause,
    string WhyNewDirectionAvoidsIt,
    int ChangeIndex,
    IReadOnlyList<string> EvidenceRefs);
