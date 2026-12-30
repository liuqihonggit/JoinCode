namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 蜂群能力契约 — 与 GoalEngine/GoalState 解耦的独立任务执行原语（按 SwarmId 独立持久化）。
/// 调用方（chat 主代理回合、goal 主代理循环、控制工具）只经本接口与工具面交互。
/// </summary>
public interface ISwarmService {
    /// <summary>提交单个蜂群（spec.Nodes 为主代理直接给出的节点 DAG）。</summary>
    Task<SwarmSubmitResult> SubmitAsync(AtomicTaskSpec spec, SessionId sessionId, CancellationToken cancellationToken = default);

    /// <summary>按批提交多个蜂群；同批 allowed_paths 不得相交。</summary>
    Task<IReadOnlyList<SwarmSubmitResult>> SubmitBatchAsync(IReadOnlyList<AtomicTaskSpec> specs, SessionId sessionId, CancellationToken cancellationToken = default);

    /// <summary>列出蜂群（会话为空时列出全部已知蜂群）。</summary>
    Task<IReadOnlyList<SwarmRecord>> ListAsync(SessionId? sessionId = null, CancellationToken cancellationToken = default);

    /// <summary>查询单个蜂群。</summary>
    Task<SwarmRecord?> GetAsync(SwarmId swarmId, CancellationToken cancellationToken = default);

    /// <summary>有界等待事件或返回 pending（单泵，不挂起会话）；可按蜂群与蜜蜂节点过滤，未命中的事件保留供后续读取。</summary>
    Task<SwarmWaitResult> WaitAsync(SessionId sessionId, IReadOnlyList<SwarmId>? swarmIds = null, int timeoutMs = 0, CancellationToken cancellationToken = default, BeeNodeId? beeNodeId = null);

    /// <summary>标记删除并后台取消、回收 worktree、归档。</summary>
    Task<bool> DeleteAsync(SwarmId swarmId, CancellationToken cancellationToken = default);

    /// <summary>控制蜂群节点（status/stop/restart/block/unblock/interrupt/replace）。</summary>
    Task<SwarmControlResult> ControlAsync(SwarmId swarmId, SwarmControlRequest request, CancellationToken cancellationToken = default);

    /// <summary>按会话从持久化恢复蜂群；运行中的孤儿节点收口为 Unmet。</summary>
    Task<int> RehydrateAsync(SessionId sessionId, CancellationToken cancellationToken = default);
}