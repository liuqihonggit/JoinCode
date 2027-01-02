namespace NativeTui.Core.Bridge;

/// <summary>
/// bridge 事件 → REPL 视图状态应用器 — ADR 0141 事件语义的唯一翻译层：
/// 会话握手（session_info 更新 banner 真实数据 + footer 初始模式 + bypass 可用性）、
/// 权限模式回执（permission_mode_changed 更新 footer）、
/// 回合生命周期驱动 Busy + SpinnerItem（BeginTurn/EndTurn），消息事件插入滚动区
/// （spinner 恒为末项），token_delta 累加 ResponseLength，token_usage 转交 TokenUsageTracker
/// 记账（footer 用量展示归 tracker，Driver 只路由不持有 UI 态），错误追加 ErrorMessageItem；
/// 工具调用聚合路由（S6 任务 7）：连续同类 Read/Grep/Glob 聚合为 CollapsedToolGroupItem
/// 单行摘要（组状态归 ToolGroupAggregator），非 Accepts 工具/其他消息事件/回合边界收组定格；
/// 小终端塌缩（ShouldCondense）时 CondensedToolProgressItem 单行替代逐条。
/// 权限请求（permission_request）经注入钩子转交 shell 挂起对话框（权限模态是 shell 层状态）；
/// 后台任务（background_task）路由常驻面板 upsert（M8-8 — (kind,taskId) 更新/插入，终态驻留）；
/// 工具进度（tool_progress）路由流式输出项原地更新（TASK065 P3 — Bash 执行中输出实时显示，
/// tool_result 到达原位替换为 ToolResultItem）。
/// 模拟路径与真实 bridge 路径共用同一套回合视图状态。
/// </summary>
public sealed class ReplBridgeDriver
{
    private readonly ReplBridgeDeps _deps;
    private readonly ReplBridgeState _state;

    /// <summary>权限请求挂起钩子（shell 注入 BeginPermissionRequest — 权限模态是 shell 层状态，Driver 只路由不持有）。</summary>

    /// <summary>代码高亮器（宿主注入的卫星插件 — null = 高亮禁用降级纯文本，MarkdownMessageItem 消费）。</summary>

    /// <summary>流式 Markdown 投影器（方案 B 卫星注入 — null = 流式项降级纯文本逐字 M8-1 行为）。</summary>
        /// <summary>issue 引用短形态上下文（DSG043 尾批 — "owner/repo"，git remote 解析注入；
    /// null = 短形态 #NNN 不展开，完整形态 owner/repo#NNN 恒展开）。</summary>

    /// <summary>令牌用量记账器（S4 契约 — 引擎 token_usage 事件转交 RecordUsage；null = 未注入不记账，
    /// 事件静默容忍（纯视图断言测试场景），footer 用量展示归 tracker 内部驱动）。</summary>

    /// <summary>终端尺寸源（S6 任务 7 塌缩路由 — ShouldCondense 的 rows 输入；null = 不塌缩恒逐条/聚合路由）。</summary>

    /// <summary>活动工具聚合组（S6 任务 7 — 连续同类 Read/Grep/Glob 聚合；非 Accepts 工具或回合边界收组定格）。</summary>

    /// <summary>活动聚合组渲染项（spinner 前落位；收组时 IsActive=false 定格为普通项）。</summary>

    /// <summary>小终端塌缩进度项（ShouldCondense 判定命中时启用 — 逐条/聚合渲染的单行替代形态；
    /// 活动工具计数归零时移除；反向切换（塌缩恢复逐条）本回合不做防边界抖动）。</summary>

    /// <summary>进行中工具调用计数（ToolCall +1 / ToolResult -1 — 塌缩判定与塌缩单行计数数据源）。</summary>

    /// <summary>活动子代理组（M7-7）— 回合内惰性建组，TurnCompleted/Interrupted 定格脱离；历史组留滚动区。</summary>

    /// <summary>活动流式正文项（M8-1 逐字流式）— 首个带 Text 的 token_delta 惰性创建落位 spinner 前，
    /// 后续增量原地追加；AssistantMessage 原位替换为完整消息项；EndTurn 兜底定格/清理。</summary>

    /// <summary>TASK181 — 本轮已定格的正文段（tool_call 边界把流式项定格成 partial — 见 ToolCall 分支）。
    /// 引擎在回合结束时还会发一条**聚合** AssistantMessage（全文 = 各段增量拼接）：两者同源，
    /// 若聚合消息再落一项就是同一段正文的第二遍（TASK180 实机对比里的"正文重复"，此前进详情页
    /// 会看到顶部一份聚合、下面按段又各一份）。有段时聚合消息直接丢弃，正文保持工具间穿插的原顺序。</summary>

    /// <summary>TASK182 — 禁用逐字流式（conhost）时的正文缓冲：增量先攒着，**在工具边界落项**。
    /// 不缓冲的话整回合只在收尾由聚合消息落一条，正文就全被搬到第一次工具调用之前 ——
    /// 同一终端里 claude 是"说一句→读→再说一句"的穿插顺序，jcc 会读成"全说完→再干所有活"。</summary>

    /// <summary>是否允许逐字流式预览（TASK069 #13 — 对齐基准 REPL.tsx:1495 `showStreamingText`）：
    /// 宿主按 `!reducedMotion && !hasCursorUpViewportYankBug()` 注入；false 时 TokenDelta 不建
    /// StreamingTextItem（等整条落定），但 ResponseLength 累加不变。默认 true 保持既有测试/调用语义。</summary>

    /// <summary>当前逐条工具行（TASK069-M2 — tool_result 到达时回填 ● 状态；塌缩/聚合路径不建行恒 null）。</summary>

    /// <summary>活动工具流式输出项（TASK065 P3 — Bash 执行中输出实时显示）— 首个 tool_progress
    /// 惰性创建落位 ToolCallItem 之后（spinner 前），后续快照原地 Update；tool_result 到达原位替换为
    /// ToolResultItem（对齐 StreamingTextItem 替换先例）；新 tool_call 到达旧项定格；EndTurn 清引用
    /// 项留存（打断场景已见输出不丢）。</summary>

    /// <summary>进行中工具信息文本（TASK066 F4 — spinner lastToolInfo 数据源）：
    /// ToolCall 时记录（所有路径统一 — 逐条/聚合/塌缩均覆盖），ToolResult 到达消费转
    /// <c>_deps.Spinner.LastToolInfo</c>（基准 AgentTool/UI.tsx:788 extractLastToolInfo 的
    /// "最近 tool_result 对应 tool_use" 语义 — 工具串行一进一出配对）；
    /// TurnInterrupted 时未消费 → 追加中断标记；EndTurn 清引用不跨回合泄漏。</summary>

    /// <summary>创建应用器（view/spinner/banner 由调用方构造并挂载，spinner 须为 Messages 末项、banner 为首项；
    /// onPermissionRequest = 权限请求挂起钩子，null = 忽略权限请求事件（纯视图断言测试场景）；
    /// codeHighlighter = 代码高亮插件（M7-5），null = 高亮禁用；
    /// tokenUsageTracker = 令牌用量记账器（S4 契约，token_usage 事件转交），null = 不记账；
    /// sizeSource = 终端尺寸源（S6 任务 7 塌缩路由），null = 不塌缩；
    /// streamingProjector = 流式 Markdown 块级增量投影器（方案 B 卫星注入），null = 纯文本降级。</summary>
    public ReplBridgeDriver(
        ReplView view,
        SpinnerItem spinner,
        BannerItem banner,
        Action<string, string>? onPermissionRequest = null,
        ICodeHighlighter? codeHighlighter = null,
        TokenUsageTracker? tokenUsageTracker = null,
        ITerminalSizeSource? sizeSource = null,
        IStreamingMarkdownProjector? streamingProjector = null,
        string? issueOwnerRepo = null,
        int shellTimeoutSeconds = 120,
        bool allowStreamingText = true,
        Action<bool>? onAuthSettled = null,
        string? workspaceRoot = null)
    {
        _deps = new ReplBridgeDeps {
            View = view,
            Spinner = spinner,
            Banner = banner,
            OnPermissionRequest = onPermissionRequest,
            OnAuthSettled = onAuthSettled,
            CodeHighlighter = codeHighlighter,
            StreamingProjector = streamingProjector,
            IssueOwnerRepo = issueOwnerRepo,
            TokenUsageTracker = tokenUsageTracker,
            SizeSource = sizeSource,
            WorkspaceRoot = workspaceRoot,
        };
        _state = new ReplBridgeState {
            ShellTimeoutSeconds = shellTimeoutSeconds,
            AllowStreamingText = allowStreamingText,
        };
    }

    /// <summary>注入上下文折叠项目标（ReplShell.SeedContent 晚期绑定 — TokenUsage 回填真实 prompt tokens；
    /// null = 宿主未启用折叠项）。</summary>
    public PromptContextItem? PromptContextItemTarget { get; set; }

    /// <summary>限时工具超时秒数（ShellExecutionConfig.AbsoluteTimeoutSeconds — Host 由会话服务解析注入；
    /// bash/powershell ToolCall 据此启动 spinner 倒计时，TASK079）。</summary>

    /// <summary>限时工具名（bridge 协议字面量 — 该类工具执行有 AbsoluteTimeoutSeconds 上限，倒计时适用）。</summary>
    private static readonly string[] TimedToolNames = ["bash", "powershell"];

    /// <summary>回合进行中（turn_started 后未 completed/interrupted）。</summary>
    public bool IsBusy { get; private set; }

    /// <summary>注入轮次序号（TASK145 — PromptInjected 到达顺序，会话内递增）。</summary>

    /// <summary>bypass 模式是否可用（引擎 session_info 报告 — settings.json 安全闸禁用时为 false，Cycler 跳过 bypass）。</summary>
    public bool BypassAvailable { get; private set; } = true;

    /// <summary>登录门禁开（引擎 session_info 报告 LoggedIn — ApiKey 有效即能对话；false 时 shell 提交本地反馈不调引擎）。</summary>
    public bool IsLoggedIn { get; private set; } = true;

    /// <summary>应用一条事件（全量分派 — switch 模式匹配穷尽由编译器保证）。</summary>
    public void Apply(BridgeEvent bridgeEvent)
    {
        if (TryApplySessionEvent(bridgeEvent)
            || TryApplyToolEvent(bridgeEvent)
            || TryApplyTextEvent(bridgeEvent))
        {
            return;
        }
    }

    /// <summary>阶段标识：上下文压缩进行中（引擎 OnStatus("compacting")）。</summary>
    private const string CompactingStatus = "compacting";

    /// <summary>压缩进行中的 spinner 文案（StatusChanged(null) 到达时据此识别并清除）。</summary>
    private const string CompactingMessage = "正在压缩上下文…";

    /// <summary>压成单行：按空白字符（空格/换行/制表）切分后以单空格连接，收拢连续空白并去掉首尾空白。</summary>
    private static string ToSingleLine(string? text) =>
        string.Join(' ', (text ?? string.Empty).Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>按字符数截断，超长尾部加省略号。</summary>
    private static string TruncateChars(string text, int max) =>
        text.Length <= max ? text : text[..Math.Max(0, max - 1)] + "…";

    private bool TryApplySessionEvent(BridgeEvent bridgeEvent)
    {
        switch (bridgeEvent)
        {
            case BridgeEvent.SessionInfo(var version, var model, var permissionMode, var bypassAvailable, var cwd, var vendor, var loggedIn, var loginHint, var loginShortHint):
                ApplySessionInfo(version, model, permissionMode, bypassAvailable, cwd, vendor, loggedIn, loginHint, loginShortHint);
                return true;
            case BridgeEvent.AuthStatusChanged(var success, _):
                // TASK188 — 认证命令结束：宿主据此重拉 Hub 模型并刷新 session_info
                _deps.OnAuthSettled?.Invoke(success);
                return true;
            case BridgeEvent.PermissionModeChanged(var mode):
                if (PermissionModeInfo.TryFromValue(mode, out var parsed))
                {
                    var previous = _deps.View.Footer.Mode;
                    var notifications = _deps.View.Footer.Notifications;
                    _deps.View.Footer = _deps.View.Footer with { Mode = parsed };
                    if (parsed == previous)
                    {
                        return true;
                    }

                    // TASK427 — 模式实际变化时入队即时轻提示（开关 0 回退静默；通知槽未挂载静默容忍）：
                    // 询问/全放行/无人值守等高风险模式走高优先级（复用 FooterBar 既有 High 警告色分级视觉），
                    // 计划/标准模式走中优先级；重复同模式事件不 fold、不改计时。
                    if (notifications is { } queued && TuiParams.GetInt("Interaction.ModeSwitchToast") != 0)
                    {
                        var priority = parsed is PermissionMode.Ask or PermissionMode.Bypass or PermissionMode.Unattended
                            ? NotificationPriority.High
                            : NotificationPriority.Medium;
                        queued.Enqueue(
                            $"权限模式 · {PermissionModeInfo.Title(parsed)}",
                            priority,
                            TimeSpan.FromMilliseconds(TuiParams.GetLong("UiStateController.NoPromptNoticeMs")));
                    }
                }
                return true;
            case BridgeEvent.TurnStarted:
                BeginTurn();
                return true;
            case BridgeEvent.ThinkingStarted:
                _deps.Spinner.Mode = SpinnerMode.Thinking;
                _deps.Spinner.ResetVerb();
                return true;
            case BridgeEvent.ThinkingEnded:
                // 思考时长由 ThinkingLifecycle 内部按墙钟计时（M6d）；
                // durationMs 供引擎侧比对，视图侧模式切换由后续事件（tool_call/token_delta）驱动。
                return true;
            case BridgeEvent.TurnCompleted:
                EndTurn();
                // 正常回合结束：清失败标记（Composer.FailureHint 占位提示不残留到下一空闲态）
                _deps.View.TurnFailed = false;
                return true;
            case BridgeEvent.TurnInterrupted:
                // TASK066 F4 — 中断路径带标记：进行中工具（pending 未消费）追加"（已中断）"状态标记
                EndTurn(interrupted: true);
                // 中断按失败处理：置失败标记（失败后空输入框占位提示消费）
                _deps.View.TurnFailed = true;
                return true;
            case BridgeEvent.CompactCompleted(var messagesSummarized, var originalTokens, var compressedTokens, var isAuto):
                ApplyCompactCompleted(messagesSummarized, originalTokens, compressedTokens, isAuto);
                return true;
            case BridgeEvent.Retry(var reason, var attempt, var maxRetries, var delayMs):
                // TASK070 E2/E3/DSG046 — spinner 行重试提示（非 ErrorMessageItem — 重试非终态，
                // 回合照常继续；EndTurn/BeginTurn 复位 Message，正常完成不残留）。
                // 原因是异常原文（可多行可超长）：压单行并按参数截断，空原因不追加。
                var retryText = $"Retrying in {Math.Max(1, (int)Math.Ceiling(delayMs / 1000.0))}s ({attempt}/{maxRetries})";
                var reasonLine = ToSingleLine(reason);
                if (reasonLine.Length > 0)
                    retryText += $" · {TruncateChars(reasonLine, TuiParams.GetInt("Spinner.MaxReasonChars"))}";
                _deps.Spinner.Message = retryText;
                return true;
            case BridgeEvent.StatusChanged(var status):
                // 阶段状态（自动压缩在回合成功后、回合结束前执行 — 此刻 spinner 仍在）：
                // 只在本提示是当前文案时清空，避免误清并行到达的重试提示。
                if (!TuiDisplayFlags.StatusMessageEnabled)
                    return true;
                if (status == CompactingStatus) {
                    _deps.Spinner.Message = CompactingMessage;
                } else if (_deps.Spinner.Message == CompactingMessage) {
                    _deps.Spinner.Message = string.Empty;
                }
                return true;
            case BridgeEvent.ContextUsage(_, _, var percentLeft):
                ApplyContextUsage(percentLeft);
                return true;
            case BridgeEvent.SessionCost(var costUsd):
                // 会话累计费用（ICostTracker 权威值）→ 常驻区费用行 + statusline {cost} 数据源
                _deps.View.Footer = _deps.View.Footer with { SessionCostUsd = costUsd };
                return true;
            case BridgeEvent.RateLimit(var status, var resetsAt, var rateLimitType):
                ApplyRateLimit(status, resetsAt, rateLimitType);
                return true;
            case BridgeEvent.HookStarted(_, var hookName, var hookEvent):
                ApplyHookStarted(hookName, hookEvent);
                return true;
            case BridgeEvent.HookProgress:
                // stdout/stderr 片段无独立展示面（spinner 行已表达「Hook 运行中」）— 消费为保事件链完整
                return true;
            case BridgeEvent.HookResponse(_, var hookName, var hookEvent, _, _, _, var exitCode, var outcome):
                ApplyHookResponse(hookName, hookEvent, exitCode, outcome);
                return true;
            default:
                return false;
        }
    }

    private bool TryApplyToolEvent(BridgeEvent bridgeEvent)
    {
        switch (bridgeEvent)
        {
            case BridgeEvent.ToolCall(var name, var args):
                // TASK069 B-4 — 工具调用开启即定格前段正文为 partial（对齐基准 messages.ts:3003
                // 新 content_block_start 清空流式文本）：agent loop text→tool→text 序列中，
                // 第二段文本须进新流式项（旧项跨工具存活会追加错位 + 落定重复）
                FinalizeStreamingItem(partOfTurnBody: true);
                FlushBufferedSegment();
                ApplyToolCall(name, args);
                _deps.Spinner.Mode = SpinnerMode.ToolUse;
                _deps.Spinner.HasActiveTools = true;
                return true;
            case BridgeEvent.ToolProgress(_, _, var progressMessage, var elapsedTimeMs):
                // TASK065 P3 — Bash/PowerShell 执行中输出快照流式上屏
                ApplyToolProgress(progressMessage, elapsedTimeMs);
                return true;
            case BridgeEvent.ToolResult(var summary, var patch, var rawOutput, var hiddenLines, var isError):
                // S2 契约统一结果项 + TASK069-M2/M5 错误标记回填
                ApplyToolResult(summary, patch, rawOutput, hiddenLines, isError);
                _deps.Spinner.HasActiveTools = false;
                return true;
            case BridgeEvent.PermissionRequest(var toolName, var description):
                if (_deps.OnPermissionRequest is { } beginPermission)
                {
                    beginPermission(toolName, description);
                }
                return true;
            case BridgeEvent.SubagentStarted(var subagentId, var agentType, var description):
                ApplySubagentStarted(subagentId, agentType, description);
                return true;
            case BridgeEvent.SubagentToolUse(var subagentId, var toolName, var summary, var tokenGain):
                _state.ActiveSubagentGroup?.RecordToolUse(subagentId, toolName, summary, tokenGain);
                return true;
            case BridgeEvent.SubagentFinished(var subagentId, var isError, var tokenTotal):
                _state.ActiveSubagentGroup?.FinishAgent(subagentId, isError, tokenTotal);
                if (_state.ActiveSubagentGroup is { AllComplete: true })
                {
                    _deps.Spinner.HasActiveTools = false;
                }
                return true;
            case BridgeEvent.BackgroundTask(var kind, var taskId, var description, var state, var detail):
                // M8-8 常驻面板 upsert — 终态驻留不随回合清理
                _deps.View.BackgroundTasks.Upsert(kind, taskId, description, state, detail);
                return true;
            case BridgeEvent.SystemNotice(var notice):
                // TASK130-A5 — 系统旁白（hook systemMessage）：独立 dim 行，不结束回合、不进对话正文
                AddMessage(new SystemNoticeItem(notice));
                return true;
            default:
                return false;
        }
    }

    private bool TryApplyTextEvent(BridgeEvent bridgeEvent)
    {
        switch (bridgeEvent)
        {
            case BridgeEvent.TokenDelta(var length, var text):
                ApplyTokenDelta(length, text);
                return true;
            case BridgeEvent.AssistantMessage(var text, var markdown, var messageId, var thinkingDurationMs, var thinkingContent, var thinkingRedacted):
                ApplyAssistantMessage(text, markdown, messageId, thinkingDurationMs, thinkingContent, thinkingRedacted);
                return true;
            case BridgeEvent.TokenUsage(var inputTokens, var outputTokens, var contextTokens, var contextLimitTokens):
                _deps.TokenUsageTracker?.RecordUsage(inputTokens, outputTokens, contextTokens, contextLimitTokens);
                if (PromptContextItemTarget is { } promptItem)
                {
                    promptItem.PromptTokens = (int)inputTokens;
                }
                return true;
            case BridgeEvent.SwarmUpdated(var swarmId, var formation, var nodes, var elapsedMs):
                ApplySwarmUpdated(swarmId, formation, nodes, elapsedMs);
                return true;
            case BridgeEvent.PromptInjected(var systemPrompt, var toolInventory, var toolCount):
                // TASK145 — 每轮一条注入折叠项：内容 = 本轮预处理后真实注入的系统提示词全文
                _state.PromptRound++;
                var injectionItem = new PromptContextItem(_state.PromptRound, systemPrompt.Length, systemPrompt, toolInventory, toolCount);
                AddMessage(injectionItem);
                PromptContextItemTarget = injectionItem;
                return true;
            case BridgeEvent.Error(var message):
                // TASK069 B-1 — Error 自身承担回合终态，避免 IsBusy 永久卡死
                EndTurn();
                // 回合失败：置失败标记（失败后空输入框占位提示消费）
                _deps.View.TurnFailed = true;
                AddMessage(new ErrorMessageItem(message));
                return true;
            default:
                return false;
        }
    }

    private void ApplyTokenDelta(int length, string? text)
    {
        _deps.Spinner.Mode = SpinnerMode.Responding;
        _deps.Spinner.HasActiveTools = false;
        _deps.Spinner.ResponseLength += length;
        if (text is { Length: > 0 } && _state.AllowStreamingText)
        {
            // M8-1 逐字流式 — 惰性建流式项（spinner 前）+ 原地追加（每帧全量重渲自然增长）
            if (_state.StreamingItem is null)
            {
                CloseActiveToolGroup();
                _state.StreamingItem = new StreamingTextItem(_deps.StreamingProjector);
                AddMessage(_state.StreamingItem);
            }
            _state.StreamingItem.Append(text);
        }
        else if (text is { Length: > 0 })
        {
            // 流式预览关闭（conhost）：不建项也不上屏，只攒着到工具边界/回合末再落项
            _state.BufferedSegment.Append(text);
        }
    }

    private void ApplySwarmUpdated(string swarmId, string formation, IReadOnlyList<SwarmNodeSnapshot> nodes, int elapsedMs)
    {
        if (!_state.SwarmGroups.TryGetValue(swarmId, out var group))
        {
            group = new SwarmGroupItem(swarmId, formation);
            _state.SwarmGroups[swarmId] = group;
            AddMessage(group);
        }

        group.ApplySnapshot(formation, nodes, elapsedMs);
    }

    private void ApplyAssistantMessage(string text, MarkdownDocument? markdown, int messageId, int thinkingDurationMs, string? thinkingContent, bool thinkingRedacted)
    {
        CloseActiveToolGroup();
        if (!_state.AllowStreamingText)
        {
            // 有工具边界 = 多段正文，尾段落还在缓冲里，先落项再丢聚合
            var bodyOnScreen = _state.TurnSegments.Count > 0 && _deps.View.Messages.IndexOf(_state.TurnSegments[0]) >= 0;
            if (bodyOnScreen)
            {
                FlushBufferedSegment();
            }
            else
            {
                _state.BufferedSegment.Clear();
                _state.TurnSegments.Clear();
            }
        }
        if (FoldAggregateIntoStreamedBody())
        {
            return;
        }
        ReplaceStreamingWithFinal(markdown is not null
            ? new MarkdownMessageItem(IssueLinkExpander.ExpandDocument(markdown, _deps.IssueOwnerRepo), _deps.CodeHighlighter, thinkingDurationMs, thinkingContent, messageId, thinkingRedacted, _deps.WorkspaceRoot)
            : new AssistantMessageItem(text, thinkingDurationMs, thinkingContent, messageId, thinkingRedacted));
    }

    /// <summary>工具调用路由（S6 任务 7 — 聚合/塌缩/逐条三分派）：
    /// ① 塌缩态已建立 → 保持塌缩（计数原地更新，防边界抖动 — 本回合不反向切换）；
    /// ② 进行中计数 +1 后满足 ShouldCondense（小终端）→ 塌缩单行项替代逐条落位；
    /// ③ 连续同类（Accepts：Read/Grep/Glob）→ 活动聚合组吸收（不落逐条 ToolCallItem，
    /// 首条惰性建组 — 组项落位 spinner 前）；
    /// ④ 非 Accepts 工具 → 收组（连续同类中断 — 聚合项定格为普通项）+ 逐条落位。
    /// 入口统一记录 pending 工具信息（TASK066 F4 — 逐条/聚合/塌缩全路径覆盖，
    /// ToolCallItem 生成点的等价超集）。</summary>
    private void ApplyToolCall(string name, string args)
    {
        // 上一个工具的流式尾巴定格（引用清空不删项 — 引擎漏发 tool_result 时不串新工具输出）
        _state.ToolStreamingItem = null;
        // TASK069-M2 — 新工具开始，上一工具行引用作废（漏发 tool_result 时不误标状态）
        _state.ActiveToolCallItem = null;
        _state.PendingToolInfo = ToolTitleFormatter.FormatToolInfo(name, args);
        // 限时工具倒计时（TASK079 — bash/powershell 执行中 spinner 显示剩余秒数，用户知道何时中断；
        // 工具名为 bridge 协议字面量 — NativeTui.Core 自包含不引用主仓枚举）
        if (TimedToolNames.Contains(name, StringComparer.Ordinal))
        {
            _deps.Spinner.ToolCountdownLabel = name;
            _deps.Spinner.BeginToolCountdown(_state.ShellTimeoutSeconds);
        }
        _state.InProgressToolCallCount++;
        if (_state.CondensedProgressItem is not null)
        {
            _state.CondensedProgressItem.ToolUses = _state.InProgressToolCallCount;
            TrackToolGroup(name, args);
            return;
        }

        if (ShouldCondenseNow())
        {
            // 组项退场（塌缩单行是唯一进度展示形态 — 组状态保留继续吸收计数，渲染项移除）
            if (_state.ActiveGroupItem is { } groupItem)
            {
                RemoveMessageItem(groupItem);
                _state.ActiveGroupItem = null;
            }

            _state.CondensedProgressItem = new CondensedToolProgressItem(_state.InProgressToolCallCount);
            AddMessage(_state.CondensedProgressItem);
            TrackToolGroup(name, args);
            return;
        }

        if (TrackToolGroup(name, args))
        {
            return;
        }

        var item = new ToolCallItem(name, args);
        _state.ActiveToolCallItem = item;
        AddMessage(item);
    }

    /// <summary>工具结果路由（S6 任务 7）— 计数递减；塌缩态计数归零移除塌缩项；
    /// 活动聚合组吸收（不落逐条 ToolResultItem — 折叠形态结果数据不逐条上屏）；
    /// 其余逐条落位（统一四段契约构造）；流式项在场时原位替换（TASK065 P3 —
    /// 输出尾巴位置落终态结果项，视觉无跳变；塌缩/聚合吸收路径移除流式项）。
    /// pending 工具信息消费（TASK066 F4 — 塌缩/聚合/逐条全路径前置：最近完成的工具
    /// 转 <c>_deps.Spinner.LastToolInfo</c>，异常序（无 pending）保持原值不动）。</summary>
    private void ApplyToolResult(string summary, DiffHunk[]? patch, string? rawOutput, int hiddenLines, bool isError)
    {
        // TASK069-M2 — 逐条工具行回填终态（● success/error 恒亮）；塌缩/聚合路径未建行，引用恒 null
        if (_state.ActiveToolCallItem is { } call)
        {
            call.Status = isError ? ToolCallStatus.Error : ToolCallStatus.Success;
            _state.ActiveToolCallItem = null;
        }

        _state.InProgressToolCallCount = Math.Max(0, _state.InProgressToolCallCount - 1);
        _deps.Spinner.EndToolCountdown();
        if (_state.PendingToolInfo is { } completed)
        {
            _deps.Spinner.LastToolInfo = completed;
            _state.PendingToolInfo = null;
        }

        if (_state.CondensedProgressItem is { } condensed)
        {
            condensed.ToolUses = _state.InProgressToolCallCount;
            if (_state.InProgressToolCallCount == 0)
            {
                RemoveMessageItem(condensed);
                _state.CondensedProgressItem = null;
            }

            RemoveToolStreamingItem();
            _state.ActiveToolGroup?.OnToolResult();
            return;
        }

        if (_state.ActiveToolGroup is { } group)
        {
            RemoveToolStreamingItem();
            group.OnToolResult();
            return;
        }

        ReplaceToolStreamingWithResult(new ToolResultItem(
            summary, patch, rawOutput, hiddenLines, codeHighlighter: _deps.CodeHighlighter, isError: isError));
    }

    /// <summary>工具进度路由（TASK065 P3）— 回合内惰性建流式项（spinner 前落位 — 紧随 ToolCallItem）
    /// + 快照原地 Update；塌缩态忽略（CondensedToolProgressItem 是唯一进度展示形态 — 既有语义）；
    /// 回合外迟到事件丢弃（IsBusy 防御 — 引擎漏发收尾时不跨回合泄漏）。progressType 不路由 —
    /// 全类型统一输出尾巴形态（bash_progress/ps_progress/query_update 等都受益）。</summary>
    private void ApplyToolProgress(string message, long? elapsedTimeMs = null)
    {
        if (!IsBusy || _state.CondensedProgressItem is not null)
        {
            return;
        }

        if (_state.ToolStreamingItem is null)
        {
            _state.ToolStreamingItem = new ToolStreamingItem();
            AddMessage(_state.ToolStreamingItem);
        }

        _state.ToolStreamingItem.Update(message, elapsedTimeMs);
    }

    /// <summary>聚合组路由 — 非 Accepts 工具到达时收组（连续同类中断）；Accepts 且无活动组时
    /// 惰性建组（aggregator + 组项 spinner 前落位）；组内 OnToolCall 计数/hint。返回 true = 组吸收。</summary>
    private bool TrackToolGroup(string name, string args)
    {
        if (_state.ActiveToolGroup is not null && !ToolGroupAggregator.Accepts(name))
        {
            CloseActiveToolGroup();
        }

        if (_state.ActiveToolGroup is null && ToolGroupAggregator.Accepts(name))
        {
            _state.ActiveToolGroup = new ToolGroupAggregator();
            _state.ActiveGroupItem = new CollapsedToolGroupItem(_state.ActiveToolGroup);
            AddMessage(_state.ActiveGroupItem);
        }

        if (_state.ActiveToolGroup is { } group)
        {
            group.OnToolCall(name, args);
            return true;
        }

        return false;
    }

    /// <summary>收组 — 聚合项定格为普通项（IsActive=false，dim 渲染）；组引用清空（下一段同类序列开新组）。</summary>
    private void CloseActiveToolGroup()
    {
        if (_state.ActiveGroupItem is not null)
        {
            _state.ActiveGroupItem.IsActive = false;
        }

        _state.ActiveToolGroup = null;
        _state.ActiveGroupItem = null;
    }

    /// <summary>小终端塌缩判定 — 进行中计数纳入本条后 ShouldCondense（AgentTool/UI.tsx L469-470）；
    /// 未注入尺寸源恒 false（不塌缩）。</summary>
    private bool ShouldCondenseNow() =>
        _deps.SizeSource is { } size
        && ToolFoldingPolicy.ShouldCondense(size.Current.Rows, _state.InProgressToolCallCount);

    /// <summary>移除滚动区指定项（找不到 no-op — 防御消息动态增删）。</summary>
    private void RemoveMessageItem(IScrollItem item)
    {
        var index = _deps.View.Messages.IndexOf(item);
        if (index >= 0)
        {
            _deps.View.Messages.RemoveAt(index);
        }
    }

    /// <summary>子代理启动 — 惰性建组（组项落位 spinner 前）+ 条目追加 + spinner 切 ToolUse（子代理运行中主循环有活跃工具）。</summary>
    private void ApplySubagentStarted(string subagentId, string agentType, string description)
    {
        CloseActiveToolGroup();
        if (_state.ActiveSubagentGroup is null)
        {
            _state.ActiveSubagentGroup = new SubagentGroupCoordinator();
            AddMessage(new SubagentGroupItem(_state.ActiveSubagentGroup));
        }

        _state.ActiveSubagentGroup.AddAgent(subagentId, agentType, description);
        _deps.Spinner.Mode = SpinnerMode.ToolUse;
        _deps.Spinner.HasActiveTools = true;
    }

    /// <summary>上下文余量路由（M8-7）— percentLeft 阈值形态写入 footer 告警槽
    /// （≤10% 告急 error / ≤25% 不足 warning / &gt;25% 清空防噪音；独立于 Notification 临时通知槽）。</summary>
    private void ApplyContextUsage(int percentLeft)
    {
        var (text, level) = FooterState.ResolveContextWarning(percentLeft);
        // TASK418 — 上下文用量块条权威口径：percentLeft 余量换已用百分比，FooterBar 常驻块条消费。
        _deps.View.Footer = _deps.View.Footer with
        {
            ContextWarning = text,
            ContextWarningLevel = level,
            ContextUsedPercent = Math.Clamp(100 - percentLeft, 0, 100),
        };
    }

    /// <summary>压缩完成路由（TASK070 C6'/DSG046 — TokenUsageTracker.Reset 注释承诺的首个调用点）：
    /// 用量快照作废重算（旧 context/limit 快照在压缩后已失真 — footer 低水位警告随之消退）；
    /// 通知槽"上下文已压缩"提示（手动/自动同文案 — 压缩本身用户可感知；tracker 未注入静默容忍）。</summary>
    private void ApplyCompactCompleted(int messagesSummarized, long originalTokens, long compressedTokens, bool isAuto)
    {
        _deps.TokenUsageTracker?.Reset();
        _deps.View.Footer.Notifications?.Enqueue(
            $"上下文已压缩（{messagesSummarized} 条摘要，{originalTokens:N0} → {compressedTokens:N0}）",
            NotificationPriority.High);
    }

    /// <summary>Hook 运行中 spinner 文案（确定性 — HookResponse 按同式匹配清空，防误清并行重试/压缩提示）。</summary>
    private static string HookRunningMessage(string hookName, string hookEvent) => $"Hook {hookEvent}: {hookName} 运行中…";

    /// <summary>Hook 开始 — spinner 行显示运行中提示（后续重试/压缩等事件可覆盖；HookResponse 同式匹配清空）。</summary>
    private void ApplyHookStarted(string hookName, string hookEvent)
    {
        _deps.Spinner.Message = HookRunningMessage(hookName, hookEvent);
    }

    /// <summary>Hook 结束 — 清匹配的运行中提示；outcome 非 success（error/cancelled）时通知槽告警（含退出码）。</summary>
    private void ApplyHookResponse(string hookName, string hookEvent, int? exitCode, string outcome)
    {
        var running = HookRunningMessage(hookName, hookEvent);
        if (_deps.Spinner.Message == running)
            _deps.Spinner.Message = string.Empty;
        if (!string.Equals(outcome, "success", StringComparison.OrdinalIgnoreCase))
        {
            var suffix = exitCode is { } code ? $"（exit {code}）" : string.Empty;
            _deps.View.Footer.Notifications?.Enqueue($"Hook {hookName} 执行未成功: {outcome}{suffix}", NotificationPriority.High);
        }
    }

    /// <summary>速率限制 — allowed 静默；allowed_warning/rejected 走通知槽（含限制类型与本地 HH:mm 重置时刻）。</summary>
    private void ApplyRateLimit(string status, long? resetsAt, string? rateLimitType)
    {
        if (string.Equals(status, "allowed", StringComparison.OrdinalIgnoreCase))
            return;
        var headline = string.Equals(status, "rejected", StringComparison.OrdinalIgnoreCase)
            ? "速率限制: 请求被限流"
            : "速率限制警告: 剩余额度不足";
        var detail = new List<string>();
        if (!string.IsNullOrWhiteSpace(rateLimitType))
            detail.Add(rateLimitType);
        if (resetsAt is { } unix && unix > 0)
            detail.Add($"{DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime:HH:mm} 重置");
        var text = headline + (detail.Count > 0 ? $"（{string.Join(" · ", detail)}）" : string.Empty);
        _deps.View.Footer.Notifications?.Enqueue(text, NotificationPriority.High);
    }

    /// <summary>应用会话握手：banner 换引擎真实数据（模型 null → "当前模型未设置"；供应商 null → 空，banner 退化无前缀）
    /// + footer 初始模式 + bypass 可用性 + 登录门禁态（footer 未登录提示真实化 — TASK060）。</summary>
    private void ApplySessionInfo(string version, string? model, string permissionMode, bool bypassAvailable, string cwd, string? vendor, bool loggedIn, string? loginHint, string? loginShortHint)
    {
        _deps.Banner.Version = version;
        _deps.Banner.Model = string.IsNullOrWhiteSpace(model) ? "当前模型未设置" : model;
        _deps.Banner.Vendor = vendor ?? string.Empty;
        _deps.Banner.LoggedIn = loggedIn;
        _deps.Banner.Cwd = cwd;
        BypassAvailable = bypassAvailable;
        IsLoggedIn = loggedIn;
        // footer 用短状态（完整原因已在启动 SystemNotice 展示），避免同一长错误在状态栏又截断一次。
        var loginError = string.IsNullOrWhiteSpace(loginShortHint)
            ? string.IsNullOrWhiteSpace(loginHint) ? "未登录 · 运行 /login" : loginHint
            : loginShortHint;
        _deps.View.Footer = _deps.View.Footer with { LoginError = loggedIn ? null : loginError };
        if (PermissionModeInfo.TryFromValue(permissionMode, out var parsed))
        {
            _deps.View.Footer = _deps.View.Footer with { Mode = parsed };
        }
    }

    /// <summary>
    /// 本回合是否隐藏 thinking 动画（斜杠命令 — TASK214）。
    /// 命令不进 LLM，却会走同一条 TurnStarted → BeginTurn 链路：真机上 `/statusline` 先闪一行
    /// 「✻ Doodling… (thinking)」英文随机动词再出结果，中文界面里既误导又违和。
    /// 由宿主在提交时置位（Consume 语义：BeginTurn 读后即复位，不影响后续真实回合）。
    /// </summary>
    public bool SuppressTurnSpinner { get; set; }

    /// <summary>开始回合：busy + spinner 挂载（Thinking 乐观模式，动词重采样，停滞计时重置）；防御性脱离子代理组与流式项（引擎漏发回合收尾时不串组/不残留）。
    /// spinner 显示（对齐基准 REPL.tsx showSpinner：isLoading 期等待/思考/工具运行的反馈 — 流式正文到达前 M8-1 前为唯一反馈）。
    /// lastToolInfo/pending 清零（TASK066 F4 — 新回合重新记录，上回合工具信息不跨回合残留）。</summary>
    public void BeginTurn()
    {
        IsBusy = true;
        // 新回合开始：清失败标记（Composer.FailureHint 占位提示不跨新回合残留）
        _deps.View.TurnFailed = false;
        _state.ActiveSubagentGroup = null;
        CloseActiveToolGroup();
        DiscardStreamingItem();
        _state.TurnSegments.Clear();
        _state.BufferedSegment.Clear();
        _state.ToolStreamingItem = null;
        _state.PendingToolInfo = null;
        _deps.View.Footer = _deps.View.Footer with { Busy = true };
        _deps.Spinner.Message = string.Empty;
        _deps.Spinner.ResponseLength = 0;
        _deps.Spinner.HasActiveTools = false;
        _deps.Spinner.LastToolInfo = null;
        var commandTurn = SuppressTurnSpinner;
        SuppressTurnSpinner = false;
        if (!commandTurn)
        {
            _deps.Spinner.ResetVerb();
            _deps.Spinner.Mode = SpinnerMode.Thinking;
            _deps.Spinner.LoadingStartMs = Environment.TickCount64;
        }

        _deps.Spinner.Hidden = commandTurn;
    }

    /// <summary>结束回合：idle + spinner 复位（消息由事件驱动，interrupted 不额外追加）；子代理组定格脱离（未完成条目定格为非错误完成）；
    /// 工具聚合组收组定格（S6 任务 7 回合边界 — 聚合项 IsActive=false 转普通项）。
    /// 流式项兜底（M8-1）：引擎被打断/异常未发 assistant_message 时 — 非空定格为 partial AssistantMessage
    /// （基准 [user, partial, interrupted] 顺序 — 已流文本不丢），空则移除（无正文零残留）。
    /// spinner Mode 复位 Thinking→Responding（修复：回合结束后思考动画续转 — Thinking 态渲染器持续 shimmer）；
    /// Hidden 置位（对齐基准：空闲非 busy 完全不渲染 spinner 行 — 不再常驻闪烁）。
    /// 中断标记（TASK066 F4）：interrupted 且 pending 未消费（工具进行中被打断）→
    /// <c>_deps.Spinner.LastToolInfo</c> 追加"（已中断）"标记后定格；正常完成漏发 result 不标记
    /// （保持最近完成态 — 引擎侧收尾事件的宽容语义）。</summary>
    public void EndTurn(bool interrupted = false)
    {
        IsBusy = false;
        _deps.Spinner.EndToolCountdown();
        var hadVisibleAnswer = _state.StreamingItem?.Text.Length > 0
            || _state.BufferedSegment.Length > 0
            || _state.TurnSegments.Count > 0;
        _state.ActiveSubagentGroup?.FinalizePending();
        _state.ActiveSubagentGroup = null;
        CloseActiveToolGroup();
        FinalizeStreamingItem();
        // TASK182 — 禁用流式时被打断/异常也可能还有攒着的正文：先落项再清账（已收到的不丢）
        FlushBufferedSegment();
        if (interrupted && hadVisibleAnswer)
        {
            // 半截回答必须有明确终态标记，避免用户把中断输出当成完整回答。
            AddMessage(new SystemNoticeItem("已中断生成 — 以上为部分回答"));
        }
        // TASK181 — 回合落幕即清段账：未发聚合消息（被打断/异常）时各段已是正文终态，不再参与折叠
        _state.TurnSegments.Clear();
        _state.ToolStreamingItem = null;
        if (interrupted && _state.PendingToolInfo is { } pending)
        {
            _deps.Spinner.LastToolInfo = $"{pending}（已中断）";
        }

        _state.PendingToolInfo = null;
        _deps.View.Footer = _deps.View.Footer with { Busy = false };
        _deps.Spinner.Message = string.Empty;
        _deps.Spinner.ResponseLength = 0;
        _deps.Spinner.HasActiveTools = false;
        _deps.Spinner.Hidden = true;
        if (_deps.Spinner.Mode == SpinnerMode.Thinking)
        {
            _deps.Spinner.Mode = SpinnerMode.Responding;
        }
    }

    /// <summary>消息插入 spinner 之前（spinner 恒为滚动区最后一项）。</summary>
    public void AddMessage(IScrollItem item) =>
        _deps.View.Messages.Insert(_deps.View.Messages.Count - 1, item);

    /// <summary>流式项原位替换为完整消息项（OnDone 路径）— 流式项位置不变（视觉无跳变），
    /// 无流式项时插入**本轮起点**而不是末尾（见 <see cref="InsertAtTurnStart"/>）。</summary>
    private void ReplaceStreamingWithFinal(IScrollItem final)
    {
        if (_state.StreamingItem is null) {
            InsertAtTurnStart(final);
            return;
        }

        var index = _deps.View.Messages.IndexOf(_state.StreamingItem);
        _state.StreamingItem = null;
        if (index < 0) {
            InsertAtTurnStart(final);
            return;
        }

        _deps.View.Messages.RemoveAt(index);
        _deps.View.Messages.Insert(index, final);
    }

    /// <summary>TASK177 — 正文插到**本轮用户消息之后**（本轮第一条工具项之前），而不是追加到末尾。
    /// 真机缺陷：conhost 关闭流式预览（<see cref="StreamingPreviewPolicy"/>：cursor-up 会 yank 视口），
    /// 整轮正文只在回合结束一次性到达 —— 一次 AssistantMessage 聚合了多趟工具往返的全部文本。
    /// 此时 AddMessage 会把它排在轮末，于是"我先读一下再回答"+最终答复落在它自己触发的工具结果**之后**，
    /// 阅读顺序颠倒（详情页与主屏同源，两处都错）。空锚点（无用户消息 / 列表异常）退回原追加语义。</summary>
    private void InsertAtTurnStart(IScrollItem final)
    {
        var anchor = -1;
        var items = _deps.View.Messages.Items;
        for (var i = items.Count - 1; i >= 0; i--) {
            if (items[i] is UserMessageItem) {
                anchor = i + 1;
                break;
            }
        }

        if (anchor < 0 || anchor >= _deps.View.Messages.Count) {
            AddMessage(final);
            return;
        }

        _deps.View.Messages.Insert(anchor, final);
    }

    /// <summary>TASK182 — 把禁用流式期间攒下的增量落成一条正文项（工具边界 / 回合收尾调用）。
    /// 落位在 spinner 之前 = 当前流尾，因此顺序与事件到达顺序一致（正文夹在两次工具调用之间）。
    /// 空缓冲零动作。</summary>
    private void FlushBufferedSegment()
    {
        if (_state.BufferedSegment.Length == 0) {
            return;
        }

        var text = _state.BufferedSegment.ToString();
        _state.BufferedSegment.Clear();
        var markdown = ProjectStreamedMarkdown(text);
        IScrollItem item = markdown is not null
            ? new MarkdownMessageItem(IssueLinkExpander.ExpandDocument(markdown, _deps.IssueOwnerRepo), _deps.CodeHighlighter, workspaceRoot: _deps.WorkspaceRoot)
            : new AssistantMessageItem(text);
        AddMessage(item);
        _state.TurnSegments.Add(item);
    }

    /// <summary>EndTurn 兜底 — 残留流式项定格（非空 → MarkdownMessageItem/AssistantMessageItem）或移除（空 — 无正文零残留）。</summary>
    private void FinalizeStreamingItem(bool partOfTurnBody = false)
    {
        if (_state.StreamingItem is null) {
            return;
        }

        if (_state.StreamingItem.Text.Length == 0) {
            DiscardStreamingItem();
            return;
        }

        var text = _state.StreamingItem.Text;
        var markdown = ProjectStreamedMarkdown(text);
        IScrollItem final = markdown is not null
            ? new MarkdownMessageItem(IssueLinkExpander.ExpandDocument(markdown, _deps.IssueOwnerRepo), _deps.CodeHighlighter, workspaceRoot: _deps.WorkspaceRoot)
            : new AssistantMessageItem(text);
        ReplaceStreamingWithFinal(final);
        if (partOfTurnBody) {
            _state.TurnSegments.Add(final);
        }
    }

    private MarkdownDocument? ProjectStreamedMarkdown(string text) {
        if (_deps.StreamingProjector is not { } projector) {
            return null;
        }

        var projected = projector.Project(text);
        if (projected.StableBlocks.Count == 0 && projected.TailBlocks is not { Count: > 0 }) {
            return null;
        }

        var blocks = projected.TailBlocks is { Count: > 0 } tail
            ? (IReadOnlyList<MarkdownBlock>)[.. projected.StableBlocks, .. tail]
            : projected.StableBlocks;
        return new MarkdownDocument(blocks);
    }

    /// <summary>TASK181 — 聚合正文落到已上屏的段上：true = 已消费（聚合消息不再建项）。
    /// 引擎在回合收尾发一条全文 AssistantMessage，其文本恰好等于本轮所有增量拼接 ——
    /// 而 tool_call 边界已把每段定格成独立项。再走一次 InsertAtTurnStart 就是同一段正文
    /// 的第二份副本，且位置被搬到轮首（TASK180 实机对比：顶部一份、下面按段又各一份）。
    /// 无段（流式关闭的 conhost 路径 / 无工具往返的单段回合）返回 false，仍走既有落定语义。
    /// 尾段落（最后一次工具之后）此刻还在流式项里，先定格再丢弃聚合 —— 否则尾段落会丢。</summary>
    private bool FoldAggregateIntoStreamedBody()
    {
        if (_state.TurnSegments.Count == 0) {
            return false;
        }

        // 段被裁掉（滚动区上限裁剪/会话清空）时不能丢聚合：否则这一回合的正文彻底消失。
        // 只认"首段仍在列表里"这一条，够用且不引入第二套账。
        if (_deps.View.Messages.IndexOf(_state.TurnSegments[0]) < 0) {
            _state.TurnSegments.Clear();
            return false;
        }

        FinalizeStreamingItem();
        _state.TurnSegments.Clear();
        return true;
    }

    /// <summary>BeginTurn 防御 — 清除上一回合残留流式项（引擎漏发收尾事件时不跨回合泄漏）。</summary>
    private void DiscardStreamingItem()
    {
        if (_state.StreamingItem is null) {
            return;
        }

        var index = _deps.View.Messages.IndexOf(_state.StreamingItem);
        _state.StreamingItem = null;
        if (index >= 0) {
            _deps.View.Messages.RemoveAt(index);
        }
    }

    /// <summary>流式项原位替换为终态结果项（tool_result 路径 — TASK065 P3）— 流式项位置不变
    ///（输出尾巴位置直接落 ToolResultItem，视觉无跳变），无流式项时退化为普通 AddMessage
    ///（对齐 ReplaceStreamingWithFinal 先例）。</summary>
    private void ReplaceToolStreamingWithResult(IScrollItem final)
    {
        if (_state.ToolStreamingItem is null) {
            AddMessage(final);
            return;
        }

        var index = _deps.View.Messages.IndexOf(_state.ToolStreamingItem);
        _state.ToolStreamingItem = null;
        if (index < 0) {
            AddMessage(final);
            return;
        }

        _deps.View.Messages.RemoveAt(index);
        _deps.View.Messages.Insert(index, final);
    }

    /// <summary>移除活动工具流式项（塌缩/聚合吸收路径 — 工具完成时尾巴退场；不在场 no-op）。</summary>
    private void RemoveToolStreamingItem()
    {
        if (_state.ToolStreamingItem is null) {
            return;
        }

        RemoveMessageItem(_state.ToolStreamingItem);
        _state.ToolStreamingItem = null;
    }
}
