namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理服务接口
/// </summary>
public interface IAgentService {
    /// <summary>
    /// 创建并启动代理
    /// </summary>
    Task<AgentInfo> SpawnAgentAsync(AgentSpawnOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// 等待代理完成（阻塞直到代理执行结束）
    /// </summary>
    Task<AgentResult> WaitForAgentAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取代理信息
    /// </summary>
    Task<AgentInfo?> GetAgentAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 停止代理
    /// </summary>
    Task<bool> StopAgentAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取可用的代理类型
    /// </summary>
    Task<List<AgentTypeInfo>> GetAvailableAgentTypesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 恢复已完成的代理 - 从 transcript 加载历史对话，继续执行
    /// </summary>
    Task<AgentInfo> ResumeAgentAsync(AgentResumeOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// 批量从 transcript 恢复所有被中断的子代理 — 列出会话下所有子代理元数据，
    /// 过滤非运行中的，逐个从 transcript.jsonl 加载历史并重新 spawn（带历史）。
    /// 适用于 Esc/关机/网络中断后用户说"恢复所有子代理运行"的场景。
    /// </summary>
    /// <param name="resumePrompt">恢复后给每个子代理的提示词（如"请继续执行你之前被中断的任务"）</param>
    /// <param name="sessionId">会话 ID（null=从当前上下文获取）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>成功恢复的子代理列表</returns>
    Task<List<AgentInfo>> ResumeAllAgentsAsync(string resumePrompt, SessionId? sessionId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// 向运行中的代理发送消息
    /// </summary>
    Task<bool> SendMessageToAgentAsync(AgentId agentId, string message, CancellationToken cancellationToken = default);

    /// <summary>
    /// 将用户输入转发给运行中的子代理 — 用户在子代理运行期间追加的输入
    /// 与 SendMessageToAgentAsync 区别：消息入 IAgentInputForwardQueue，由子代理每轮 LLM 调用前主动消费
    /// </summary>
    Task<bool> ForwardUserInputToAgentAsync(AgentId agentId, string userInput, CancellationToken cancellationToken = default);

    /// <summary>
    /// 向运行中的代理发送结构化消息 — 对齐 TS SendMessageTool 结构化消息路由
    /// </summary>
    Task<bool> SendStructuredMessageAsync(AgentId agentId, StructuredMessageData structuredData, string rawMessage, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取代理的待处理消息
    /// </summary>
    Task<IEnumerable<AgentMessageInfo>> GetAgentMessagesAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 代理完成事件（后台代理完成时触发）
    /// </summary>
    event EventHandler<AgentCompletedEventArgs>? AgentCompleted;

    /// <summary>
    /// 获取代理的进度信息
    /// </summary>
    Task<AgentProgress?> GetAgentProgressAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 流式运行子智能体 — 对齐 TS runAgent AsyncGenerator
    /// 返回 IAsyncEnumerable 实时输出子智能体的执行进度
    /// 前台模式：调用方通过 await foreach 实时消费
    /// </summary>
    IAsyncEnumerable<AgentStreamChunk> RunAgentStreamAsync(AgentSpawnOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取所有正在运行的代理
    /// </summary>
    Task<IEnumerable<RunningAgentInfo>> GetRunningAgentsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 按 ID 获取运行中的代理 — O(1) 字典查找，避免 GetRunningAgentsAsync + FirstOrDefault 的 O(n) 线性检索
    /// </summary>
    /// <param name="agentId">代理 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>运行中的代理信息；不存在或非运行状态返回 null</returns>
    Task<RunningAgentInfo?> GetRunningAgentByIdAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按 ID 获取子代理活动历史 — O(1) 字典查找，返回最多 200 条活动条目快照
    /// </summary>
    /// <param name="agentId">代理 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>活动历史快照；代理不存在返回 null</returns>
    Task<IReadOnlyList<AgentActivityEntry>?> GetAgentActivityHistoryAsync(AgentId agentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按名称查找运行中子代理的 ID — O(1) 字典查找
    /// 匹配键: DisplayName → Name → Description → Id（均精确匹配，大小写不敏感）
    /// 几百个子代理场景下用 map 替代遍历，路由性能 O(1)
    /// </summary>
    /// <returns>匹配的 agentId，未找到返回 null</returns>
    Task<AgentId?> FindAgentIdByNameAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取指定子代理的 worktree 隔离目录 — 供 GUI 右键直达资源管理器。
    /// 未启用 worktree 或代理不存在返回 null。
    /// </summary>
    Task<string?> GetAgentWorktreePathAsync(AgentId agentId, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);
}
