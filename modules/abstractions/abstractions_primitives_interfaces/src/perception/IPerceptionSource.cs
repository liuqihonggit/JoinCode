namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 感知源 — 只读快照契约（ADR 0217）。
/// <para>
/// 实现约束：禁止等待任何后台任务完成、禁止在收集内启动长任务、禁止把源失败伪装成空结果。
/// 超时与降级由 <c>PerceptionSession</c> 统一负责；源自身只负责尽快返回当前事实。
/// </para>
/// </summary>
public interface IPerceptionSource {
    /// <summary>源名称 — 诊断与降级提示的唯一标识。</summary>
    string Name { get; }

    /// <summary>源类别。</summary>
    PerceptionSourceKind Kind { get; }

    /// <summary>收集当前快照 — 有界、只读、可取消。</summary>
    /// <param name="cancellationToken">取消令牌（超时由调用方预算控制）。</param>
    /// <returns>句柄与事件快照；源不可用时标记 <see cref="PerceptionSourceResult.Unavailable"/>。</returns>
    Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 支持收尾前强制 flush 的感知源（DSG073）— 模型准备结束时把尚未到期的定时/一般事件转为必达，要求处理完再收尾。
/// </summary>
public interface IEndFlushPerceptionSource {
    /// <summary>标记下一次收集强制返回全部待投递事件（按各等级 flush_on_end 开关）。</summary>
    void FlushForEnd();
}

/// <summary>
/// 观察 LLM 输出的感知源（DSG075）— 用于接收 LLM 填写的语义感知字段；
/// 模型可以忽略填写要求，源必须如实记录未填写，不得由主机伪造。
/// </summary>
public interface ILlmOutputPerceptionSource {
    /// <summary>观察一轮模型输出文本（可为空）；解析失败/未填写必须保持原状态。</summary>
    /// <param name="content">模型本轮返回的文本内容。</param>
    void ObserveModelOutput(string? content);
}

/// <summary>
/// 观察 ReAct 真实行为的感知源（DSG076 / ADR 0240）— 只有主机观察到工具调用或最终直接回复，
/// 才允许把“LLM 报告前置就绪”推进为“行为执行中”，禁止主机代填行为。
/// </summary>
public interface IActionPerceptionSource {
    /// <summary>观察到一个工具调用开始执行（仅在真实开始后调用）。</summary>
    /// <param name="toolName">工具名。</param>
    void ObserveToolCallStarted(string toolName);

    /// <summary>观察到一个工具调用完成。</summary>
    /// <param name="toolName">工具名。</param>
    /// <param name="succeeded">工具是否成功（非错误结果）。</param>
    void ObserveToolCallCompleted(string toolName, bool succeeded);

    /// <summary>观察到无工具调用的最终直接回复。</summary>
    void ObserveDirectResponse();
}