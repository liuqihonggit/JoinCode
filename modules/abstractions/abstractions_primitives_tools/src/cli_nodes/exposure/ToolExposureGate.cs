namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具暴露门控（ADR 0266）— 可组合 <see cref="FlagsAttribute"/> 枚举，解释为「同时满足」。
/// <para>
/// 三层枚举：<see cref="ToolTier"/>（工具所属层）→ <see cref="ToolExposure"/>（通道：怎么调）→
/// 本枚举（门控：何时可被 AI 调用）。组合示例：<c>OnError | WithinTimeWindow</c> =
/// 报错后才暴露，且只在触发后的时间窗口内可调用（窗口秒数取 <see cref="ToolExposureSpec.WindowSeconds"/>，
/// 缺省用参数 <c>ToolExposure.GateWindowSeconds</c>）。
/// </para>
/// </summary>
[Flags]
public enum ToolExposureGate {
    /// <summary>未设置任何门控（非法；YAML 至少写一个门控）。</summary>
    None = 0,

    /// <summary>常驻暴露：与 DSG068 静态暴露一致，不可与其他门控组合。</summary>
    Always = 1 << 0,

    /// <summary>报错后才暴露：最近一次工具调用失败（错误信号置位）时可被 AI 调用，下一次成功调用即收回。</summary>
    OnError = 1 << 1,

    /// <summary>仅在一定时间窗口内可调用：窗口起点取触发门控的事件时刻（无触发门控时为进程起点），超时自动收回。</summary>
    WithinTimeWindow = 1 << 2,

    /// <summary>上下文地图检索开启且已注入 map 指针后才暴露（原 recall_map 硬编码条件的 YAML 化，DSG084）。</summary>
    OnContextMapPointer = 1 << 3,

    /// <summary>AI 主动斜杠入口开启时才暴露（原 slash_call 硬编码条件的 YAML 化，DSG084）。</summary>
    OnAiSlashEnabled = 1 << 4,
}

/// <summary>单个工具的暴露说明（ADR 0266）— 来自 <c>tool_exposure.yaml</c> 的 <c>tools</c> / <c>dynamic_tools</c>。</summary>
/// <param name="Id">工具 id（全局唯一）。</param>
/// <param name="Channel">默认暴露通道（怎么调用：原生 tools 字段 / CLI 目录）。</param>
/// <param name="Gate">暴露门控（何时可被 AI 调用，可组合）。</param>
/// <param name="WindowSeconds">时间窗口秒数；null 时用参数 <c>ToolExposure.GateWindowSeconds</c>。</param>
/// <param name="Summary">动态工具的协议摘要（静态工具为 null，摘要仍取 base.yaml / node.yaml）。</param>
public sealed record ToolExposureSpec(
    string Id,
    ToolExposure Channel,
    ToolExposureGate Gate,
    int? WindowSeconds = null,
    string? Summary = null);