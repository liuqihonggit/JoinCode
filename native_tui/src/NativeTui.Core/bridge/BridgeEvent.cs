namespace NativeTui.Core.Bridge;

/// <summary>
/// bridge 事件（Engine → TUI，读子进程 stdout）— ADR 0141 事件契约：
/// 会话握手（session_info）、权限模式（permission_mode_changed）、
/// 回合生命周期（turn_started/completed/interrupted）、思考（thinking_started/ended）、
/// 工具（tool_call/tool_result/permission_request）、流式（token_delta）、

/// 用量汇总（token_usage）、消息（assistant_message/error）、
/// 后台任务（background_task — M8-8 常驻面板 upsert）。/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SessionInfo), "session_info")]
[JsonDerivedType(typeof(AuthStatusChanged), "auth_status_changed")]
[JsonDerivedType(typeof(PermissionModeChanged), "permission_mode_changed")]
[JsonDerivedType(typeof(TurnStarted), "turn_started")]
[JsonDerivedType(typeof(ThinkingStarted), "thinking_started")]
[JsonDerivedType(typeof(ThinkingEnded), "thinking_ended")]
[JsonDerivedType(typeof(ToolCall), "tool_call")]
[JsonDerivedType(typeof(ToolProgress), "tool_progress")]
[JsonDerivedType(typeof(ToolResult), "tool_result")]
[JsonDerivedType(typeof(PermissionRequest), "permission_request")]
[JsonDerivedType(typeof(TokenDelta), "token_delta")]
[JsonDerivedType(typeof(AssistantMessage), "assistant_message")]
[JsonDerivedType(typeof(TokenUsage), "token_usage")]
[JsonDerivedType(typeof(TurnCompleted), "turn_completed")]
[JsonDerivedType(typeof(TurnInterrupted), "turn_interrupted")]
[JsonDerivedType(typeof(CompactCompleted), "compact_completed")]
[JsonDerivedType(typeof(Retry), "retry")]
[JsonDerivedType(typeof(SubagentStarted), "subagent_started")]
[JsonDerivedType(typeof(SubagentToolUse), "subagent_tool_use")]
[JsonDerivedType(typeof(SubagentFinished), "subagent_finished")]
[JsonDerivedType(typeof(ContextUsage), "context_usage")]
[JsonDerivedType(typeof(BackgroundTask), "background_task")]
[JsonDerivedType(typeof(SystemNotice), "system_notice")]
[JsonDerivedType(typeof(PromptInjected), "prompt_injected")]
[JsonDerivedType(typeof(SwarmUpdated), "swarm_updated")]
[JsonDerivedType(typeof(Error), "error")]
[JsonDerivedType(typeof(StatusChanged), "status")]
[JsonDerivedType(typeof(SessionCost), "session_cost")]
[JsonDerivedType(typeof(RateLimit), "rate_limit")]
[JsonDerivedType(typeof(HookStarted), "hook_started")]
[JsonDerivedType(typeof(HookProgress), "hook_progress")]
[JsonDerivedType(typeof(HookResponse), "hook_response")]
public abstract record BridgeEvent
{
    /// <summary>
    /// 回函确认流水号（ADR 0150）— 关联触发的请求 seq。
    /// null 表示非请求触发事件或旧客户端兼容。
    /// </summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ulong? AckSeq { get; init; }

    /// <summary>
    /// 查询身份（ADR 0165）— 由该查询产生的事件都带同一 queryId；会话级事件不带。
    /// null 表示旧对端/非查询事件（兼容旧 JSON）。
    /// </summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QueryId? QueryId { get; init; }

    /// <summary>
    /// 会话握手（引擎启动后首条事件）— 版本/当前模型/权限模式/bypass 可用性/cwd/供应商/登录态/未登录原因。
    /// Model 为 null 表示引擎未设置模型（banner 显示"当前模型未设置"）；
    /// Vendor 为 null 表示引擎未上报（banner 退化为不带供应商前缀，旧引擎兼容）；
    /// LoggedIn 默认 true（旧引擎未上报登录态不拦截 — 仅新引擎显式 false 时 TUI 门禁关闭）；
    /// LoginHint 为 Hub 下发的未登录原因（如「环境变量 DEEPSEEK_API_KEY 被上游拒绝」），null 时回退固定文案。
    /// </summary>
    public sealed record SessionInfo(string Version, string? Model, string PermissionMode, bool BypassAvailable, string Cwd, string? Vendor = null, bool LoggedIn = true, string? LoginHint = null, string? LoginShortHint = null) : BridgeEvent;

    /// <summary>
    /// 认证结算（TASK188 — 来自 IEventConsumer.OnAuthStatus 的结束回调）：
    /// /login、/oauth-refresh 等认证命令结束时通知宿主刷新会话信息与 Hub 模型目录，
    /// 否则登录成功后横幅仍停留在旧模型、TUI 登录门也不会重新判态（必须重启才生效）。
    /// ErrorText 为 null 表示认证成功；失败时携带命令侧错误文案（宿主不刷新）。
    /// </summary>
    public sealed record AuthStatusChanged(bool Success,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ErrorText = null) : BridgeEvent;

    /// <summary>权限模式切换回执（mode 为引擎实际生效值 — 安全闸拦截时与请求值不同）。</summary>
    public sealed record PermissionModeChanged(string Mode) : BridgeEvent;

    /// <summary>回合开始（busy 挂载 spinner）。</summary>
    public sealed record TurnStarted() : BridgeEvent;

    /// <summary>进入思考（spinner Thinking 模式）。</summary>
    public sealed record ThinkingStarted() : BridgeEvent;

    /// <summary>思考结束（驱动 ThinkingLifecycle）。</summary>
    public sealed record ThinkingEnded(long DurationMs) : BridgeEvent;

    /// <summary>工具调用消息（bullet + bold 工具名 + args）。</summary>
    public sealed record ToolCall(string Name, string Args) : BridgeEvent;

    /// <summary>
    /// 工具执行中进度流式增量（TASK065 P3 — Bash/PowerShell 执行中实时输出取代"卡住到结束才见结果"）：
    /// ProgressType 透传引擎侧既有类型（bash_progress/ps_progress/query_update/...）；
    /// Message 为进度文本（bash_progress 为当前 stdout 最近行快照 — 多行文本）。
    /// Driver 路由流式项原地更新（ToolCallItem 之后的输出尾巴），tool_result 到达时原位替换为
    /// ToolResultItem（对齐 StreamingTextItem 替换先例）— 与引擎侧 ToolProgress 逐字段镜像。
    /// </summary>
    /// <param name="ElapsedTimeMs">工具已用时间（毫秒）— Bash/PowerShell 执行进度权威值，无则省略（TASK069 #16）</param>
    public sealed record ToolProgress(string ToolName, string ProgressType, string Message,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ElapsedTimeMs = null) : BridgeEvent;

    /// <summary>
    /// 工具结果摘要（⎿ 缩进项）；Patch 非空时渲染为结构化 diff 块（M7-2 StructuredDiff）。
    /// Patch null 不输出字段（WhenWritingNull — 与引擎侧 ToolResult 契约逐字节一致，旧 JSON 兼容）。
    /// RawOutput 为工具原始输出多行文本（引擎侧预截断防超长原始输出撑爆 JSON 行 — 渲染层折叠 +
    /// Ctrl+O 展开消费；null 不输出字段 WhenWritingNull — 单行结果 summary 已完整表达不带此字段，
    /// 旧 JSON golden 零破坏）；HiddenLines 为折叠隐藏行数（0 不输出字段 WhenWritingDefault —
    /// 引擎侧权威计算：原始总行数 − 预览上限，含预截断丢弃估算）；
    /// IsError 为工具失败标记（TASK069-M2/M5 — 圆点错误色 + 结果错误形态的权威来源；
    /// 此前只折成摘要文本 "Error: " 前缀，结构化标记在投影层丢失。false 不输出字段 —
    /// 旧 JSON golden 零破坏）。
    /// </summary>
    public sealed record ToolResult(string Summary,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DiffHunk[]? Patch = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RawOutput = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int HiddenLines = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsError = false) : BridgeEvent;

    /// <summary>
    /// 权限请求（工具执行前需用户确认 — TUI 模态对话框）。Demo 进程内路径由 SimulatedEngine 事件驱动；
    /// 真实宿主路径不经此事件（TuiPermissionBridge.Confirm 同步回调直挂 ReplShell.BeginPermissionRequest）。
    /// </summary>
    public sealed record PermissionRequest(string ToolName, string Description) : BridgeEvent;

    /// <summary>
    /// 流式 token 增量（spinner ResponseLength 累加）。M8-1 逐字流式：Text 携带本次增量文本
    /// （渲染层 StreamingTextItem 原地追加 — 对齐基准流式行）；null 不输出字段（WhenWritingNull —
    /// 旧引擎纯计数形态逐字节兼容，Length 语义保留供 spinner 计数）。
    /// </summary>
    public sealed record TokenDelta(int Length,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null) : BridgeEvent;

    /// <summary>
    /// 完整助手消息（追加滚动区）。Markdown 非空时渲染为块模型（M7-4）；
    /// null 不输出字段（WhenWritingNull — 引擎侧旧协议逐字节一致，降级纯文本路径）。
    /// TASK062 结构化：MessageId（回合序号 — Ctrl+O 定位/transcript 对账，UI 不显示数字本身）/
    /// ThinkingDurationMs（思考时长 — 0 = 无思考不渲染思考行）/ ThinkingContent（CoT 全文 —
    /// null 不输出字段，Ctrl+O 展开渲染）；三者末尾可选参数向后兼容（同 SessionInfo.Vendor 先例）。
    /// ThinkingRedacted（TASK069 #18 — 思考被服务端脱敏，无 CoT 文本，transcript/verbose 渲染
    /// "✻ Thinking…" 存根；默认 false 不输出字段，旧协议零破坏）。
    /// </summary>
    public sealed record AssistantMessage(string Text,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MarkdownDocument? Markdown = null,
        int MessageId = 0,
        int ThinkingDurationMs = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ThinkingContent = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ThinkingRedacted = false) : BridgeEvent;

    /// <summary>回合完成（idle）。</summary>
    public sealed record TurnCompleted() : BridgeEvent;

    /// <summary>
    /// 回合令牌用量汇总（引擎 OnDone 收尾发射 — 紧随 assistant_message 之后、turn_completed 之前；
    /// TUI 侧 TokenUsageTracker 记账驱动 footer 展示）。
    /// InputTokens/OutputTokens 恒输出（引擎 OnDone usage 的 PromptTokens/CompletionTokens 投影）；
    /// ContextTokens/ContextLimitTokens 为上下文窗口占用/上限（null 不输出字段 WhenWritingNull —
    /// 引擎暂无 context window 数据源时省略，通道预留待接线）。
    /// </summary>
    public sealed record TokenUsage(long InputTokens, long OutputTokens,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ContextTokens = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ContextLimitTokens = null) : BridgeEvent;

    /// <summary>回合被打断（idle）。</summary>
    public sealed record TurnInterrupted() : BridgeEvent;

    /// <summary>
    /// 上下文压缩完成（TASK070 C6/DSG046 — 与引擎侧 CompactCompleted 逐字段镜像）：
    /// Driver 路由 TokenUsageTracker.Reset（压缩警告抑制 — 旧快照作废重算 footer 低水位）
    /// + 通知槽"上下文已压缩"提示；IsAuto 区分手动（/compact）与自动（回合末阈值触发）。
    /// </summary>
    public sealed record CompactCompleted(int MessagesSummarized, long OriginalTokens, long CompressedTokens, bool IsAuto) : BridgeEvent;

    /// <summary>
    /// 自动重试通知（TASK070 E2/DSG046 — 与引擎侧 Retry 逐字段镜像）：Driver 路由 spinner 行
    /// "Retrying in Xs (N/M)" 提示（非 ErrorMessageItem — 重试非终态，回合照常继续）。
    /// </summary>
    public sealed record Retry(string Reason, int Attempt, int MaxRetries, int DelayMs) : BridgeEvent;

    /// <summary>
    /// 引擎阶段状态（与引擎侧 StatusChanged 逐字段镜像）：Status 为阶段标识（"compacting" = 上下文压缩进行中），
    /// null 表示阶段结束。Driver 路由 spinner 行提示，非终态。
    /// </summary>
    public sealed record StatusChanged(string? Status) : BridgeEvent;


    /// <summary>
    /// 子代理启动（M7-7 分组渲染入口）— Driver 惰性建组（回合内首个子代理创建组项落位滚动区），
    /// 同回合内全部子代理归一组（分组语义 = 按 turn，基准按 messageId 批次 — 本项目 bridge 协议无消息边界）。
    /// </summary>
    public sealed record SubagentStarted(string SubagentId, string AgentType, string Description) : BridgeEvent;

    /// <summary>
    /// 子代理工具活动（进度增量）— 组内条目计数/令牌累计 + 最后活动更新（基准 agent_progress 流式 append 语义；
    /// 本项目路由到组条目原地更新，不逐条刷屏）。TokenGain = 本次活动新增令牌（参数名避开嵌套类型 TokenDelta）。
    /// </summary>
    public sealed record SubagentToolUse(string SubagentId, string ToolName, string Summary, int TokenGain) : BridgeEvent;

    /// <summary>子代理完成 — 条目定格（isError 聚合组头 ● 红；基准基准 agent 完成态 Done）。</summary>
    public sealed record SubagentFinished(string SubagentId, bool IsError, int TokenTotal) : BridgeEvent;

    /// <summary>
    /// 上下文余量（M8-7 TASK064 P1 — 引擎回合粒度上报，footer 告警数据源）：
    /// PromptTokens 当前回合已耗 / ContextWindowTokens 窗口总量 / PercentLeft 剩余百分比
    /// （引擎侧算好 — TUI 侧零计算直路由：≤10% 告急 error、≤25% 不足 warning、&gt;25% 清空防噪音）。
    /// </summary>
    public sealed record ContextUsage(int PromptTokens, int ContextWindowTokens, int PercentLeft) : BridgeEvent;

    /// <summary>后台任务状态更新（M8-8 — upsert 语义：按 (kind,taskId) 更新/插入面板条目；终态由 state 自含）。
    /// Detail 为已格式化的耗时说明（ADR 0177 — 引擎只在有活跃口径时带值，缺失即为 null）。</summary>
    public sealed record BackgroundTask(string Kind, string TaskId, string Description, string State,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null) : BridgeEvent;

    /// <summary>错误（含诱导说明）。</summary>
    public sealed record Error(string Message) : BridgeEvent;

    /// <summary>系统旁白（TASK130-A5 — hook <c>systemMessage</c>）：独立 dim 行，不结束回合、不进对话正文。</summary>
    public sealed record SystemNotice(string Message) : BridgeEvent;

    /// <summary>每轮提示词注入快照（TASK145 — 预处理后本轮真实注入的系统提示词全文 +
    /// 请求 tools 字段的基础工具清单；ReplBridgeDriver 据此建该轮 PromptContextItem，逐轮可见可回看）。</summary>
    public sealed record PromptInjected(string SystemPrompt, string? ToolInventory, int ToolCount) : BridgeEvent;

    /// <summary>蜂群编队快照/增量更新（按 SwarmId 原地 upsert 到 SwarmGroupItem，支持嵌套与 DAG 依赖展示）。</summary>
    public sealed record SwarmUpdated(
        string SwarmId,
        string Formation,
        IReadOnlyList<SwarmNodeSnapshot> Nodes,
        int ElapsedMs = 0) : BridgeEvent;

    /// <summary>
    /// 会话累计费用（引擎 ICostTracker 权威值 — 每回合记账后上报）：Driver 路由
    /// FooterState.SessionCostUsd（常驻区费用行 + statusline {cost} 数据源）。
    /// </summary>
    public sealed record SessionCost(decimal CostUsd) : BridgeEvent;

    /// <summary>
    /// 速率限制快照（引擎 IRateLimitTracker 更新 — status: allowed/allowed_warning/rejected；
    /// ResetsAt 为 Unix 秒，RateLimitType 为 five_hour/seven_day 等）。Driver 对 allowed 静默，
    /// 其余走通知槽告警（常驻区右列可见）。
    /// </summary>
    public sealed record RateLimit(string Status, long? ResetsAt, string? RateLimitType) : BridgeEvent;

    /// <summary>Hook 开始执行（引擎 IHookOrchestrator HookStartedEvent）— Driver 写 spinner 行运行中提示。</summary>
    public sealed record HookStarted(string HookId, string HookName, string HookEvent) : BridgeEvent;

    /// <summary>Hook 执行中输出（HookProgressEvent stdout/stderr 片段 — TUI 无独立展示面，消费为保事件链完整）。</summary>
    public sealed record HookProgress(string HookId, string HookName, string HookEvent, string? Stdout, string? Stderr) : BridgeEvent;

    /// <summary>
    /// Hook 执行结束（HookResponseEvent）— Driver 清 spinner 行提示；outcome 非 success
    /// （success/error/cancelled）或非零退出码时通知槽告警。
    /// </summary>
    public sealed record HookResponse(
        string HookId,
        string HookName,
        string HookEvent,
        string? Output,
        string? Stdout,
        string? Stderr,
        int? ExitCode,
        string Outcome) : BridgeEvent;
}

/// <summary>蜂群单节点状态快照（零引擎依赖 DTO，由宿主投影到 TUI）。</summary>
public sealed record SwarmNodeSnapshot(
    string NodeId,
    string Role,
    string Goal,
    string State,
    int Depth = 0,
    IReadOnlyList<string>? DependsOn = null,
    int ToolUses = 0,
    int Tokens = 0,
    string? LastActivity = null,
    bool IsError = false);
