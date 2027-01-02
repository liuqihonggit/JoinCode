namespace NativeTui.Core.Repl;

/// <summary>
/// footer 渲染状态 — 聚合基准 PromptInputFooter Props 的可渲染子集：
/// 左侧模式指示（PromptInputFooterLeftSide）+ agents 导航提示（v2.1.303 实测 `← for agents`，
/// 本地基准快照无此字面量，数据源为用户终端第一手文本）
/// + 右侧登录错误（Notifications apiKeyStatus missing，error 色）
/// + 右侧浮层通知（如 effort `◐ medium · /effort`，基准 12s 超时通知，dim；TASK428 P0-1
/// 浮层槽 — 不占常驻行、不进入高度链）。
/// </summary>
public sealed record FooterState
{
    /// <summary>权限模式（左侧模式指示；默认 Auto = 引擎标准模式 — 无模式指示）。</summary>
    public PermissionMode Mode { get; init; } = PermissionMode.Auto;

    /// <summary>是否忙（输入 ❯ dim + 左侧追加 dim esc to interrupt）。</summary>
    public bool Busy { get; init; }

    /// <summary>当前输入模式（Prompt / Bash — Bash 时左侧改显 `! bash 模式 · Enter 执行 · Esc 返回`）。</summary>
    public InputMode InputMode { get; init; } = InputMode.Prompt;

    /// <summary>当前是否有模态对话框（权限/问答/命令输入/模型选择等）占用焦点；为 true 时隐藏左侧
    /// 「esc 打断 / ? 查看快捷键」提示，避免与对话框内的 Esc 语义冲突（例如 /login 输入框已写「Esc 取消」）。</summary>
    public bool ModalDialogActive { get; init; }

    /// <summary>agents 导航提示（非 busy 时以 ` · ` 追加在左侧模式串后，dim）。</summary>
    public string? AgentsHint { get; init; }

    /// <summary>右侧登录错误（右对齐 error 色，如 "Not logged in · Run /login"）。</summary>
    public string? LoginError { get; init; }

    /// <summary>滚离底部提示（ReplView 在消息区非钉底且有可滚动历史时挂载；占用左侧状态提示槽
    /// 替代快捷键提示，不新增 footer 行 — 避免视口高度变化触发重钉底）。</summary>
    public string? ScrollHint { get; init; }

    /// <summary>静态通知（TASK428 P0-1 浮层槽 — 模式行右侧右对齐 dim，如 "◐ medium · /effort"；
    /// 不参与 footer 高度链，非空不增行）。静态回退层 — 动态队列 <see cref="Notifications"/>
    /// 未接线或无当前显示时生效；种子来源 <see cref="ReplHostState.FooterHint"/>（配置引导）。</summary>
    public string? Notification { get; init; }

    /// <summary>
    /// 上下文余量告警文本（M8-7 TASK064 P1 — 行 2 右对齐，色由 ContextWarningLevel 决定；null = 无告警）。
    /// 独立槽位于 Notification：通知是临时态（effort 12s 超时/transcript 提示，ReplShell 覆盖管理），
    /// 告警是持续态（直到余量回升 &gt;25% 或 /compact）— 互不覆盖；共存时告警优先渲染。
    /// 数据源 context_usage 事件（引擎权威 percentLeft）— 与 Tokens tracker 的累计口径互补。
    /// </summary>
    public string? ContextWarning { get; init; }

    /// <summary>上下文余量告警级别（决定 ContextWarning 渲染色 — None 时不渲染）。</summary>
    public ContextAlertLevel ContextWarningLevel { get; init; }

    /// <summary>
    /// 上下文已用百分比（0..100；TASK418 页脚用量块条数据源 — context_usage 事件投影；null = 未上报不渲染）。
    /// 与 <see cref="ContextWarning"/> 互补：告警行仅在余量 ≤25% 出现，块条在有数据时常驻；
    /// 告警行在位时块条退让，避免两份上下文信息同屏。
    /// </summary>
    public int? ContextUsedPercent { get; init; }

    /// <summary>
    /// percentLeft → 告警形态（TokenWarning.tsx:166-177 汉化）：≤10% 告急（error 色）/ ≤25% 不足（warning 色）/
    /// &gt;25% 清空（基准 auto-compact 常态显示 N% 简化为告警区才显示 — 防噪音）。
    /// </summary>
    public static (string? Text, ContextAlertLevel Level) ResolveContextWarning(int percentLeft) => percentLeft switch
    {
        <= 10 => ($"上下文告急 ({percentLeft}%) · 运行 /compact", ContextAlertLevel.Critical),
        <= 25 => ($"上下文不足 ({percentLeft}%) · 运行 /compact", ContextAlertLevel.Warning),
        _ => (null, ContextAlertLevel.None),
    };

    /// <summary>动态通知队列（TASK428 P0-1 浮层槽 — 模式行右侧优先消费 <see cref="ReplNotifications.Current"/>；
    /// 队列状态机由渲染帧 Tick 推进；null = 未接线回退静态 <see cref="Notification"/>；不参与高度链）。
    /// 聚合决策：record 增持有状态组件引用而非 FooterBar 持字段 — FooterState 保持
    /// 渲染状态投影单一通道（FooterBar 无状态可多实例），Driver/Shell 以 with 表达式挂载；
    /// FooterState 无相等性消费方（全部替换式更新），引用字段不影响既有语义。</summary>
    public ReplNotifications? Notifications { get; init; }

    /// <summary>Token 用量跟踪（footer 右侧 TokenWarning 渲染源 — Driver 契约
    /// <see cref="TokenUsageTracker.RecordUsage"/> 接线；null = 未接线不渲染）。</summary>
    public TokenUsageTracker? Tokens { get; init; }

    /// <summary>
    /// vim 模式指示（TASK066 板块 E 连线 E3 — 左侧 INSERT 指示渲染源）：INSERT 态 "-- INSERT --"
    ///（dim）、NORMAL 态 null 不渲染（基准 PromptInputFooterLeftSide.tsx:170/191 —
    /// isVimModeEnabled() &amp;&amp; vimMode === "INSERT" 才显示，NORMAL 无指示）；
    /// null 亦涵盖 vim 关闭（构造默认 — 零渲染变化）。
    /// </summary>
    public string? VimMode { get; init; }

    /// <summary>
    /// 会话累计费用（美元 — 引擎 session_cost 事件直填，ICostTracker 权威值；null = 未上报不渲染）。
    /// 常驻区块条+费用合并行与 statusline {cost} 共用此唯一数据源。
    /// </summary>
    public decimal? SessionCostUsd { get; init; }

    /// <summary>
    /// 后台任务运行中数量（每帧由 RenderController 从 BackgroundTaskPanel.RunningCount 同步；
    /// 0 = 不渲染 — 常驻区只在有运行中任务时追加计数行，面板本体仍常驻输入区上方）。
    /// </summary>
    public int BackgroundRunningCount { get; init; }

    /// <summary>费用显示格式 — 与 /cost 的 CostCommand.FormatCost 同口径：≥$0.5 两位小数，否则四位小数。</summary>
    public static string FormatCost(decimal costUsd) => costUsd >= 0.5m
        ? "$" + Math.Round((double)costUsd, 2).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
        : "$" + costUsd.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// 自定义状态行（statusline 键激活 — /statusline format 模板经 StatusLineTemplateRenderer
    /// 渲染后的文本）：Row2 右侧最优先渲染（用户自定义状态行常驻，对齐 TS statusLine 常驻语义；
    /// 上下文告警等瞬态信息退让 — 告警持续态由 ContextWarning 独立槽承接时用户可 /statusline off）。
    /// null = 未启用（statusline.enabled != true 或无模板 — 零渲染变化）。
    /// </summary>
    public string? StatusLine { get; init; }

    /// <summary>
    /// 自定义状态行对齐方式（statusline.align 设置读取；默认 <see cref="StatusLineAlign.Right"/>
    /// = 旧行为右对齐，其余来源未配置时零渲染变化）。
    /// </summary>
    public StatusLineAlign StatusLineAlignment { get; init; } = StatusLineAlign.Right;
}

/// <summary>自定义状态行对齐方式（statusline.align：left/center/right/spread）。</summary>
public enum StatusLineAlign
{
    /// <summary>左对齐（贴帧左缘）。</summary>
    Left = 0,

    /// <summary>水平居中。</summary>
    Center = 1,

    /// <summary>右对齐（贴帧右缘 — 默认旧行为）。</summary>
    Right = 2,

    /// <summary>按 `|` 分段均布整行；窄屏/单段/段间空隙为 0 降级原顺序紧凑拼接。</summary>
    Spread = 3,
}

/// <summary>上下文余量告警级别（M8-7 — 三色形态选色键：告急 error / 警告 warning / 无 None）。</summary>
public enum ContextAlertLevel
{
    /// <summary>无告警（余量 &gt;25% 安全区 — 不显示防噪音）。</summary>
    None = 0,

    /// <summary>警告（余量 ≤25% — warning 色 `上下文不足 (N%) · 运行 /compact`）。</summary>
    Warning = 1,

    /// <summary>告急（余量 ≤10% — error 色 `上下文告急 (N%) · 运行 /compact`）。</summary>
    Critical = 2,
}
