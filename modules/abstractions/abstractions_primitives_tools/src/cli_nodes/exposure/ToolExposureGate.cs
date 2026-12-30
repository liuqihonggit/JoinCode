namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具暴露门控（ADR 0266）— 可组合 <see cref="FlagsAttribute"/> 枚举，解释为「同时满足」。
/// <para>
/// 四层枚举：<see cref="ToolTier"/>（工具所属层）→ <see cref="ToolExposure"/>（通道：怎么调）→
/// 本枚举（门控：何时可被 AI 调用）→ <see cref="ToolExposureDelivery"/>（送达：静态工具面 / 聊天记录追加公告）。
/// 组合示例：<c>OnError | WithinTimeWindow</c> = 报错后才暴露，且只在触发后的时间窗口内可调用
/// （窗口秒数取 <see cref="ToolExposureSpec.WindowSeconds"/>，缺省用参数 <c>ToolExposure.GateWindowSeconds</c>）。
/// </para>
/// </summary>
[Flags]
public enum ToolExposureGate {
    /// <summary>未设置任何门控（非法；YAML 至少写一个门控）。</summary>
    None = 0,

    /// <summary>常驻暴露：与 DSG068 静态暴露一致，不可与其他门控组合。</summary>
    Always = 1 << 0,

    /// <summary>报错后才暴露：最近一次工具调用失败（错误信号置位）时可被 AI 调用，下一次成功调用清除错误信号。</summary>
    OnError = 1 << 1,

    /// <summary>仅在一定时间窗口内可调用：窗口起点取触发门控的事件时刻（无触发门控时为进程起点），超时后不再公告。</summary>
    WithinTimeWindow = 1 << 2,

    /// <summary>上下文地图检索开启且已注入 map 指针后才暴露（原 recall_map 硬编码条件的 YAML 化，DSG084）。</summary>
    OnContextMapPointer = 1 << 3,

    /// <summary>AI 主动斜杠入口开启时才暴露（原 slash_call 硬编码条件的 YAML 化，DSG084）。</summary>
    OnAiSlashEnabled = 1 << 4,
}

/// <summary>
/// 暴露送达方式（ADR 0266 第四层，由门控派生）— 决定「条件暴露」以什么形态到达模型。
/// <para>
/// 不变量：同一会话内协议 <c>tools</c> 字段与系统提示词只由 <see cref="StaticSurface"/> 工具决定，
/// 不随运行期门控信号变化；门控工具一律经 <see cref="HistoryAppend"/> 进聊天记录（append-only），
/// 因此不会打断前缀缓存（tools/system 前缀逐请求逐字节稳定）。
/// </para>
/// </summary>
public enum ToolExposureDelivery {
    /// <summary>静态工具面：<c>gate: [always]</c>，进入原生 tools 字段或首轮 CLI 目录，逐会话稳定。</summary>
    StaticSurface,

    /// <summary>聊天记录追加公告：<c>gate != always</c>，静态面不可见；门控打开时向聊天记录追加一条公告消息（含调用命令与有效期）。</summary>
    HistoryAppend
}

/// <summary>单个工具的暴露说明（ADR 0266）— 来自 <c>tool_exposure.yaml</c> 的 <c>tools</c> / <c>dynamic_tools</c>。</summary>
/// <param name="Id">工具 id（全局唯一）。</param>
/// <param name="Channel">默认暴露通道（怎么调用：原生 tools 字段 / CLI 命令）。</param>
/// <param name="Gate">暴露门控（何时可被 AI 调用，可组合）。</param>
/// <param name="WindowSeconds">时间窗口秒数；null 时用参数 <c>ToolExposure.GateWindowSeconds</c>。</param>
/// <param name="Summary">一句话说明；门控工具必填（追加公告正文用），常驻工具与动态工具可为协议摘要。</param>
/// <param name="Params">参数表（门控工具必填，如 <c>--filePath string 必填 失败的路径；--exitCode integer 可选 退出码</c>）：追加公告直接内联「怎么传参」，模型不必先多跑一次 --help。</param>
/// <param name="Placement">执行放置（ADR 0267）：in_process / process / mcp。</param>
/// <param name="StateScope">状态边界（ADR 0267）：session / workspace / external。</param>
/// <param name="GroupId">所属分组 id（primary / CLI 组 / dynamic）。</param>
public sealed record ToolExposureSpec(
    string Id,
    ToolExposure Channel,
    ToolExposureGate Gate,
    int? WindowSeconds = null,
    string? Summary = null,
    string? Params = null,
    ToolPlacement Placement = ToolPlacement.InProcess,
    ToolStateScope StateScope = ToolStateScope.Session,
    string? GroupId = null) {
    /// <summary>送达方式（由门控派生）：常驻 → 静态工具面；门控 → 聊天记录追加公告。</summary>
    public ToolExposureDelivery Delivery => Gate == ToolExposureGate.Always
        ? ToolExposureDelivery.StaticSurface
        : ToolExposureDelivery.HistoryAppend;
}