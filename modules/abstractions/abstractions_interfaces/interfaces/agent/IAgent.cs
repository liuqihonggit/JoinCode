
namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 通用 Agent 接口 — 协调者和执行者共用
/// 身份信息通过 ObjectId 获取（ObjectId.SequenceId / ObjectId.UniqueId / ObjectId.DisplayName）
/// 角色通过 Role 属性区分：Coordinator（协调者）或 Executor（执行者）
/// 只声明行为能力：执行/暂停/恢复/取消/重置
/// </summary>
public interface IAgent : IAsyncDisposable {
    /// <summary>获取对象标识。</summary>
    ObjectId ObjectId { get; }
    /// <summary>获取代理名称。</summary>
    string Name { get; }
    /// <summary>获取代理角色。</summary>
    AgentRole Role { get; }
    /// <summary>获取执行器变体。</summary>
    ExecutorVariant? Variant { get; }
    /// <summary>获取父对象标识。</summary>
    ObjectId? ParentObjectId { get; }
    /// <summary>获取所属会话标识。</summary>
    ObjectId SessionId { get; }

    /// <summary>获取任务描述。</summary>
    string Task { get; }
    /// <summary>获取或设置任务执行状态（唯一状态源；原 State 别名已收敛）。</summary>
    TaskExecutionStatus Status { get; set; }
    /// <summary>获取或设置开始时间。</summary>
    DateTime? StartedAt { get; set; }
    /// <summary>获取或设置完成时间。</summary>
    DateTime? CompletedAt { get; set; }
    /// <summary>获取聊天历史记录。</summary>
    MessageList ChatHistory { get; }
    /// <summary>获取系统提示词。</summary>
    string? SystemPrompt { get; }
    /// <summary>获取或设置指令文本。</summary>
    string? Instruction { get; set; }

    /// <summary>获取子代理选项。</summary>
    SubAgentOptions Options { get; }
    /// <summary>获取子代理上下文。</summary>
    SubAgentContext? Context { get; }
    /// <summary>获取运行时端口（输入转发 / 延迟邮件 / 输出通道 / 契约通知 / 重试与轮内注入回调）。</summary>
    AgentRuntimePorts Ports { get; }
    /// <summary>添加上下文信息。</summary>
    void AddContext(string context);

    /// <summary>异步执行任务并返回结果。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<SubAgentResult> ExecuteAsync(CancellationToken cancellationToken = default);
    /// <summary>异步流式执行任务。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    IAsyncEnumerable<AgentStreamChunk> ExecuteStreamAsync(CancellationToken cancellationToken = default);
    /// <summary>暂停执行。</summary>
    void Pause();
    /// <summary>恢复执行。</summary>
    void Resume();
    /// <summary>请求打断当前轮（TASK063 steer — 邮箱 InterruptAndSend 消息路由触发；
    /// 当前 LLM 轮尽快收尾，转发消息下轮开头消费）。</summary>
    void RequestSteer();
    /// <summary>取消执行。</summary>
    void Cancel();
    /// <summary>重置代理状态。</summary>
    void Reset();
}