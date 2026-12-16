namespace Core.Query;

/// <summary>
/// ReAct 循环阶段（ADR 0216）— 控制流显式化，状态必须可观察。
/// <para>每次查询实例从 <see cref="Perceiving"/> 起跑；每轮迭代按 Reasoning → Acting/Observing 或 Finalizing 迁移。</para>
/// </summary>
public enum QueryLoopPhase {
    /// <summary>未启动（构造初值）。</summary>
    None,

    /// <summary>感知 — 有界收集后台/远程/钩子/系统事件与运行中句柄。</summary>
    Perceiving,

    /// <summary>推理 — LLM 调用（含重试自环）。</summary>
    Reasoning,

    /// <summary>执行 — 工具调用（有副作用，不可回退）。</summary>
    Acting,

    /// <summary>观察 — 工具结果写回历史与循环检测。</summary>
    Observing,

    /// <summary>收尾 — 轮次闸门、Stop hook、必达事件复查。</summary>
    Finalizing,

    /// <summary>终态：正常完成（唯一交付出口）。</summary>
    Completed,

    /// <summary>终态：失败（重试耗尽/最大迭代/循环熔断）。</summary>
    Failed,

    /// <summary>终态：取消（用户/宿主取消，已发生的工具副作用不可撤销）。</summary>
    Cancelled,
}

/// <summary>
/// ReAct 循环语义操作 — 转换表唯一键的组成部分（ADR 0216 / TASK285 状态机规范）。
/// </summary>
public enum QueryLoopOperation {
    /// <summary>启动查询。</summary>
    BeginQuery,

    /// <summary>感知阶段完成（含降级）。</summary>
    PerceptionCompleted,

    /// <summary>LLM 返回且带工具调用。</summary>
    ResponseWithToolCalls,

    /// <summary>LLM 返回且无工具调用。</summary>
    ResponseWithoutToolCalls,

    /// <summary>当前 LLM 调用重试（状态自环）。</summary>
    Retry,

    /// <summary>进入下一轮迭代 — 文本纠正/继续一轮后重新感知。</summary>
    NextIteration,

    /// <summary>本轮工具全部执行完成。</summary>
    ToolsCompleted,

    /// <summary>观察完成，进入下一轮感知。</summary>
    ObservationCompleted,

    /// <summary>收尾被闸门/Stop hook/必达事件拦截，回灌后继续推理。</summary>
    StopBlocked,

    /// <summary>正常完成。</summary>
    Complete,

    /// <summary>失败终止。</summary>
    Fail,

    /// <summary>取消。</summary>
    Cancel,
}