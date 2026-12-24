namespace JoinCode.Dream.Pipeline;


/// <summary>
/// Dream 管道上下文 — 中间件间共享的可变状态
/// </summary>
public sealed class DreamContext : PipelineContextBase {
    /// <summary>Dream 请求</summary>
    public required DreamRequest Request { get; init; }
    /// <summary>取消令牌</summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>会话 ID 集合</summary>
    public IEnumerable<string> SessionIds { get; set; } = [];
    /// <summary>任务 ID</summary>
    public TaskId? TaskId { get; set; }
    /// <summary>系统提示词</summary>
    public string? SystemPrompt { get; set; }
    /// <summary>用户提示词</summary>
    public string? UserPrompt { get; set; }
    /// <summary>合并结果</summary>
    public string? ConsolidationResult { get; set; }
    /// <summary>Dream 结果</summary>
    public DreamResult? Result { get; set; }

    /// <summary>是否已通过门控检查</summary>
    public bool GateChecked { get; set; }
    /// <summary>是否已扫描会话</summary>
    public bool SessionsScanned { get; set; }
    /// <summary>是否已注册任务</summary>
    public bool TaskRegistered { get; set; }
    /// <summary>是否已构建提示词</summary>
    public bool PromptBuilt { get; set; }
    /// <summary>本次整合是否使用固定预算元记忆模式（由提示构建中间件设置，记录中间件据此落盘）</summary>
    public bool MetaMemoryPersistEnabled { get; set; }
    /// <summary>LLM 是否已完成</summary>
    public bool LlmCompleted { get; set; }
    /// <summary>是否已记录回合</summary>
    public bool TurnRecorded { get; set; }
    /// <summary>任务是否已完成</summary>
    public bool TaskCompleted { get; set; }

    /// <summary>时间门读到的前次合并时刻（TASK071 — gate 设置，注册中间件消费为 PriorMtime，
    /// kill/失败回滚锁到该值 — 对齐 TS priorMtime 语义）。</summary>
    public long PriorMtime { get; set; }

    /// <summary>整合锁（gate 注入 — 成功 WriteNow/失败回滚共用；null = 无锁降级旧时间门）。</summary>
    public ConsolidationLock? Lock { get; set; }
}