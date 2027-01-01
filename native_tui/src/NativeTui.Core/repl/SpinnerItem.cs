namespace NativeTui.Core.Repl;

/// <summary>
/// Spinner 滚动项 — 对齐基准 SpinnerAnimationRow + Spinner.tsx 的 50ms 帧组装：
/// marginTop 1 + 行内容（glyph + 消息 + 状态 parts）。内部持有 SpinnerAnimator 跨帧状态，
/// 每次 Render 以 AnimTimeMs 推进一帧；elapsed 用墙钟（暂停感知）。
/// 状态 parts：suffix → timer → tokens(↓/↑) → thinking，` · ` dim 分隔，
/// 整体 dim 括号包裹（thinkingOnly 例外：单 part shimmer 色无括号）；
/// 渐进宽度门控 availableSpace = columns - messageWidth - 5（对齐基准 Progressive width gating）。
/// 扩展态（通知与 footer 域 S4）：三态显示 — Hidden（零输出）&gt; IsIdle（dim 静态空闲行）&gt;
/// 正常动画 + 时间驱动提示行（elapsed &gt; 30s /btw、&gt; 1800s /clear — 帧拍 elapsed 通道复用，
/// 基准 Spinner.tsx:255-259）+ 终端字符集分支（<see cref="SpinnerCharsets"/> — darwin/ghostty）。
/// </summary>
public sealed class SpinnerItem : IScrollItem, IAnimatable, ICompactAware
{
    /// <summary>倒计时 part 前缀（限时工具名 — Driver 按工具名置定，bash/powershell）。</summary>
    public string ToolCountdownLabel { get; set; } = "bash";

    /// <summary>思考 shimmer 常量（基准 THINKING_INACTIVE，非 theme 键）。</summary>
    private static readonly Color ThinkingInactive = Color.FromRgb(153, 153, 153);

    /// <summary>思考 shimmer 亮色端（基准 THINKING_INACTIVE_SHIMMER）。</summary>
    private static readonly Color ThinkingInactiveShimmer = Color.FromRgb(185, 185, 185);

    /// <summary>思考 shimmer 延迟（基准 THINKING_DELAY_MS）。</summary>
    private static readonly int ThinkingDelayMs = TuiParams.GetInt("SpinnerItem.ThinkingDelayMs"); // yaml默认 3000

    /// <summary>思考 shimmer 周期秒（基准 THINKING_GLOW_PERIOD_S）。</summary>
    private static readonly double ThinkingGlowPeriodS = TuiParams.GetDouble("SpinnerItem.ThinkingGlowPeriodS"); // yaml默认 2

    /// <summary>裸 "thinking" 宽度（缩退阈值，基准 THINKING_BARE_WIDTH）。</summary>
    private static readonly int ThinkingBareWidth = TuiParams.GetInt("SpinnerItem.ThinkingBareWidth"); // yaml默认 8

    /// <summary>思考态渐进文案 + 琥珀色阶总开关（TASK418：1 = 按时长换档并在超时后暖化为 Warning；0 = 固定旧短语与灰色）。</summary>
    private static readonly int ThinkingPhasePhrasesEnabled = TuiParams.GetInt("SpinnerItem.ThinkingPhasePhrases");

    /// <summary>进入「思考更多中」档的时长阈值（ms，TASK418 三档文案）。</summary>
    private static readonly int ThinkingDeepAfterMs = TuiParams.GetInt("SpinnerItem.ThinkingDeepAfterMs");

    /// <summary>进入「仍在思考」档的时长阈值（ms，TASK418 三档文案）。</summary>
    private static readonly int ThinkingLongAfterMs = TuiParams.GetInt("SpinnerItem.ThinkingLongAfterMs");

    /// <summary>思考色阶开始暖化为琥珀的时长阈值（ms，TASK418 色阶）。</summary>
    private static readonly int ThinkingAmberAfterMs = TuiParams.GetInt("SpinnerItem.ThinkingAmberAfterMs");

    /// <summary>30s 后无需 verbose 也显示 timer/tokens（基准 SHOW_TOKENS_AFTER_MS）。</summary>
    private static readonly long ShowTokensAfterMs = TuiParams.GetLong("SpinnerItem.ShowTokensAfterMs"); // yaml默认 30000

    /// <summary>/btw 提示阈值（基准 Spinner.tsx:258 — elapsed &gt; 30_000ms 且未用过 /btw）。</summary>
    private static readonly long BtwTipThresholdMs = TuiParams.GetLong("SpinnerItem.BtwTipThresholdMs"); // yaml默认 30000

    /// <summary>/clear 提示阈值（基准 Spinner.tsx:257 — elapsed &gt; 1_800_000ms）。</summary>
    private static readonly long ClearTipThresholdMs = TuiParams.GetLong("SpinnerItem.ClearTipThresholdMs"); // yaml默认 1800000

    /// <summary>/btw 提示文案（汉化 — 基准 "Use /btw to ask a quick side question..."）。</summary>
    private const string BtwTipText = "/btw 记录随想";

    /// <summary>/clear 提示文案（汉化 — 基准 "Use /clear to start fresh when switching topics..."）。</summary>
    private const string ClearTipText = "/clear 清理上下文";

    /// <summary>提示行前缀（汉化 — 基准 `Tip: ${effectiveTip}`）。</summary>
    private const string TipPrefix = "提示: ";

    private readonly SpinnerAnimator _animator = new();

    /// <summary>随机源（动词懒采样用，测试注入种子）。</summary>
    private Random _random = Random.Shared;

    /// <summary>懒采样缓存的随机动词（Message 空时生效；基准 useState 挂载采样一次）。</summary>
    private string? _cachedVerb;

    /// <summary>动词文案（调用方拼接 '…'，基准 message = verb + '…'）；空时 fallback 随机动词。</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>随机源（默认 Random.Shared；测试注入种子验证确定性）。</summary>
    public Random Random
    {
        get => _random;
        set
        {
            _random = value;
            _cachedVerb = null;
        }
    }

    /// <summary>重采样动词（新回合挂载语义：ResetVerb 后下一帧重新随机）。</summary>
    public void ResetVerb() => _cachedVerb = null;

    /// <summary>覆盖色（非空时替代 theme.Claude 且抑制停滞红，基准 overrideColor 语义）。</summary>
    public Color? OverrideColor { get; set; }

    /// <summary>覆盖 shimmer 色（非空时替代 theme.ClaudeShimmer）。</summary>
    public Color? OverrideShimmerColor { get; set; }

    /// <summary>spinner 模式。</summary>
    public SpinnerMode Mode { get; set; } = SpinnerMode.Responding;

    /// <summary>是否有活动工具（重置停滞计时）。</summary>
    public bool HasActiveTools { get; set; }

    /// <summary>当前响应长度（token 数 ×4 的字符量）。</summary>
    public int ResponseLength { get; set; }

    /// <summary>减弱动态。</summary>
    public bool ReducedMotion { get; set; }

    /// <summary>verbose（恒显 timer/tokens）。</summary>
    public bool Verbose { get; set; }

    /// <summary>后缀部件（如 stop hook 提示，首个 part）。</summary>
    public string? SpinnerSuffix { get; set; }

    /// <summary>思考力度后缀（如 " hard"，基准 getEffortSuffix）。</summary>
    public string EffortSuffix { get; set; } = string.Empty;

    /// <summary>思考生命周期状态机（内部驱动，Mode==Thinking 触发）。</summary>
    private readonly ThinkingLifecycle _thinkingLifecycle = new();

    /// <summary>动画时钟（50ms 帧累计；M6 接真实时钟，测试直接注入）。</summary>
    public long AnimTimeMs { get; set; }

    /// <summary>墙钟当前值（elapsed 计算）。</summary>
    public long WallNowMs { get; set; }

    /// <summary>本轮开始墙钟。</summary>
    public long LoadingStartMs { get; set; }

    /// <summary>暂停开始墙钟（非空时 elapsed 冻结至此时刻）。</summary>
    public long? PauseStartMs { get; set; }

    /// <summary>累计已暂停毫秒。</summary>
    public long TotalPausedMs { get; set; }

    /// <summary>隐藏态（对齐基准 REPL.tsx showSpinner：空闲非 busy 完全不渲染 — 高度 0）。
    /// driver BeginTurn/EndTurn 驱动（busy=显示：等待/思考/工具运行反馈；idle=隐藏：基准空闲无 spinner 行）。</summary>
    public bool Hidden { get; set; }

    /// <summary>空闲态（子代理运行中 leader 空闲 — 显示 dim 静态空闲行替代动画 spinner，
    /// 基准 Spinner.tsx:229 leaderIsIdle 分支：规避 useStalledAnimation 3s 无新 token 误报停滞红；
    /// 接线方（SubagentGroup/Driver 域）判定 leader 空闲 + 有运行中子代理时置 true）。
    /// 优先级低于 <see cref="Hidden"/>、高于正常动画。</summary>
    public bool IsIdle { get; set; }

    /// <summary>空闲态显示文本（默认 "空闲"；接线方可传变体如 "已工作 Ns" — 基准 Worked for 分支汉化通道）。</summary>
    public string IdleText { get; set; } = "空闲";

    /// <summary>外部基础提示文本（时间提示未激活时的兜底层 — 基准 spinnerTip prop；null = 无）。</summary>
    public string? SpinnerTip { get; set; }

    /// <summary>提示开关（基准 settings.spinnerTipsEnabled !== false；默认开）。</summary>
    public bool TipsEnabled { get; set; } = true;

    /// <summary>spinner 12 帧往返序列（终端字符集分支 — Windows Terminal/默认 `*` 集、
    /// ghostty `✽→*`、darwin `✳`，见 <see cref="SpinnerCharsets"/>；null = 默认集
    /// <see cref="SpinnerMath.SpinnerFrames"/> — 既有消费方零改动兼容）。</summary>
    public string[]? Frames { get; set; }

    /// <summary>工具执行倒计时截止墙钟（WallNowMs 时基 — bash/powershell 等限时工具执行中
    /// 显示剩余秒数，让用户知道何时自动中断；null = 无倒计时。TASK079 用户指令）。</summary>
    private long? _toolCountdownEndMs;

    /// <summary>工具执行倒计时总秒数（显示 "剩余 Ns/总秒" 的分母）。</summary>
    private int _toolCountdownTotalSeconds;

    /// <summary>开始工具执行倒计时（限时工具 ToolCall 时调用 — Driver 传 ShellExecutionConfig 超时）。</summary>
    public void BeginToolCountdown(int totalSeconds) {
        _toolCountdownTotalSeconds = totalSeconds;
        _toolCountdownEndMs = WallNowMs + totalSeconds * 1000L;
    }

    /// <summary>结束工具执行倒计时（ToolResult/TurnInterrupted/EndTurn — 工具不再限时运行）。</summary>
    public void EndToolCountdown() => _toolCountdownEndMs = null;

    /// <summary>最近完成工具信息行文本（TASK066 F4 — 基准 AgentTool/UI.tsx:788-868 extractLastToolInfo +
    /// AgentProgressLine.tsx:117 显示形态：spinner 行下方 dim `⎿  工具名: 主参数摘要`；
    /// null/空 = 无不渲染。Driver 在 ToolCall 记录 pending、ToolResult 消费更新、
    /// 中断（TurnInterrupted）追加"（已中断）"标记 — 数据源唯一通道）。</summary>
    public string? LastToolInfo { get; set; }

    /// <summary>小终端塌缩抑制（TASK066 F3 — 基准 AgentTool/UI.tsx:490-503 condensed mode：
    /// 塌缩单行替代逐条进度时 lastToolInfo 行不渲染；ReplView 渲染前经 ICompactAware 投影，
    /// 对齐 IVerboseAware 投影先例）。</summary>
    public bool Compact { get; set; }

    /// <summary>内容高度 = Hidden ? 0 : IsIdle ? margin 1 + 空闲行 1 : margin 1 + 行 1 + lastToolInfo 0/1 + 提示行 0/1。
    /// 空闲态无提示行（基准 leaderIsIdle 分支独立 return，不渲染 tip）；lastToolInfo 行塌缩抑制
    ///（<see cref="Compact"/> — TASK066 F3 基准 condensed mode 进度细节不渲染）。</summary>
    public int MeasureHeight(int width) => Hidden ? 0 : IsIdle ? 2 : 2 + LastToolHeight() + TipHeight();

    /// <summary>lastToolInfo 行高（0 = 无信息或塌缩抑制 — TASK066 F4）。</summary>
    private int LastToolHeight() => LastToolInfo is { Length: > 0 } && !Compact ? 1 : 0;

    /// <summary>提示行高（0 = 无生效提示）。</summary>
    private int TipHeight() => EffectiveTip(ElapsedMs()) is null ? 0 : 1;

    /// <summary>渲染：margin 行留空，行内容 = glyph + 消息 + 状态 parts（消息空时随机动词 + '…'）；
    /// Hidden 时零输出（不动画不占行）；IsIdle 时静态空闲行（dim ✻ + 文本，无动画）；
    /// lastToolInfo 行（最近完成工具 — TASK066 F4）与提示行（时间驱动 — elapsed &gt; 30s / &gt; 1800s）
    /// 依次追加在 spinner 行下方。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        if (Hidden)
        {
            return;
        }

        if (IsIdle)
        {
            RenderIdle(screen, frame);
            return;
        }

        var message = EffectiveMessage();
        var messageColor = OverrideColor ?? theme.Claude;
        var shimmerColor = OverrideShimmerColor ?? theme.ClaudeShimmer;
        var glimmerWidth = StringWidth.Of(message);
        var state = _animator.Tick(AnimTimeMs, ResponseLength, HasActiveTools, ReducedMotion, Mode, glimmerWidth);
        var row = frame with { Y = frame.Y + 1, Height = 1 };
        SpinnerRow.Render(screen, row, theme, message, messageColor, shimmerColor, Mode, RenderState(state), ReducedMotion, AnimTimeMs, Frames);
        var thinking = _thinkingLifecycle.Tick(Mode == SpinnerMode.Thinking, WallNowMs, EffortSuffix);
        RenderStatus(screen, row, theme, state, glimmerWidth, thinking);
        var lastToolRows = LastToolHeight();
        if (lastToolRows > 0)
        {
            RenderLastToolInfo(screen, frame);
        }

        RenderTip(screen, frame with { Y = frame.Y + lastToolRows, Height = frame.Height - lastToolRows });
    }

    /// <summary>空闲态渲染（基准 Spinner.tsx:229-238 leaderIsIdle 分支）：
    /// margin 行留空 + dim `✻ {IdleText}`（静态无动画）。</summary>
    private void RenderIdle(Screen screen, Rect frame)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var row = frame.Y + 1;
        var col = screen.WriteText(row, frame.X, Figures.TeardropAsterisk, dim, frame.Right);
        screen.WriteText(row, col, $" {IdleText}", dim, frame.Right);
    }

    /// <summary>提示行渲染（spinner 行下方 — 基准 Spinner.tsx:294-298 MessageResponse 形态）：
    /// dim 缩进前缀 `  ⎿  ` + dim 提示文本。</summary>
    private void RenderTip(Screen screen, Rect frame)
    {
        if (EffectiveTip(ElapsedMs()) is not { } tip)
        {
            return;
        }

        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var row = frame.Y + 2;
        var col = screen.WriteText(row, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        screen.WriteText(row, col, tip, dim, frame.Right);
    }

    /// <summary>lastToolInfo 行渲染（TASK066 F4 — 基准 AgentProgressLine.tsx:117 形态：
    /// spinner 行下方 paddingLeft 3 + dim `⎿  ` 前缀 + dim 工具信息文本，
    /// 与提示行同缩进形态（<see cref="Figures.ToolResultIndent"/>）；行位置 frame.Y+2）。</summary>
    private void RenderLastToolInfo(Screen screen, Rect frame)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var row = frame.Y + 2;
        var col = screen.WriteText(row, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        screen.WriteText(row, col, LastToolInfo, dim, frame.Right);
    }

    /// <summary>生效提示（基准 Spinner.tsx:255-259 链，nextTask 通道无消费方暂缺）：
    /// 关 → null；elapsed &gt; 1800s /clear &gt; elapsed &gt; 30s /btw &gt; 外部 <see cref="SpinnerTip"/> 兜底。</summary>
    /// <param name="elapsedMs">本轮已进行毫秒（暂停感知 — <see cref="ElapsedMs"/>）。</param>
    private string? EffectiveTip(long elapsedMs) => !TipsEnabled ? null
        : elapsedMs > ClearTipThresholdMs ? TipPrefix + ClearTipText
        : elapsedMs > BtwTipThresholdMs ? TipPrefix + BtwTipText
        : SpinnerTip is { Length: > 0 } tip ? TipPrefix + tip
        : null;

    /// <summary>生效消息：显式 Message 优先，空时随机动词 + '…'（基准 verb = overrideMessage ?? randomVerb; message = verb + '…'）。</summary>
    private string EffectiveMessage() =>
        Message.Length > 0 ? Message : (_cachedVerb ??= SpinnerVerbs.SampleChinese(_random)) + "…";

    /// <summary>overrideColor 抑制停滞红（基准 stalledIntensity={overrideColor ? 0 : ...}）。</summary>
    private SpinnerAnimState RenderState(SpinnerAnimState state) =>
        OverrideColor is null ? state : state with { StalledIntensity = 0 };

    /// <summary>状态行计算结果（parts + thinkingOnly 标志）。</summary>
    private readonly record struct StatusRow(List<(string Text, int StyleId)> Parts, bool ThinkingOnly);

    private void RenderStatus(Screen screen, Rect row, Theme theme, SpinnerAnimState state, int glimmerWidth, ThinkingState thinking)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var status = ComputeStatus(screen, theme, state, dim, glimmerWidth, row.Width, thinking);
        if (status.Parts.Count == 0)
        {
            return;
        }

        var statusX = row.X + 2 + glimmerWidth + 1;
        if (statusX >= row.Right)
        {
            return;
        }

        if (status.ThinkingOnly)
        {
            screen.WriteText(row.Y, statusX, status.Parts[0].Text, status.Parts[0].StyleId, row.Right);
            return;
        }

        var col = screen.WriteText(row.Y, statusX, "(", dim, row.Right);
        for (var i = 0; i < status.Parts.Count; i++)
        {
            if (i > 0)
            {
                col = screen.WriteText(row.Y, col, Figures.MiddotSeparator, dim, row.Right);
            }

            col = screen.WriteText(row.Y, col, status.Parts[i].Text, status.Parts[i].StyleId, row.Right);
        }

        screen.WriteText(row.Y, col, ")", dim, row.Right);
    }

    /// <summary>计算状态 parts 与 thinkingOnly（对齐基准 Progressive width gating + parts 组装顺序）。</summary>
    private StatusRow ComputeStatus(Screen screen, Theme theme, SpinnerAnimState state, int dim, int glimmerWidth, int columns, ThinkingState thinking)
    {
        var elapsedMs = ElapsedMs();
        var leaderTokens = (int)Math.Round(state.DisplayedResponseLength / 4.0, MidpointRounding.AwayFromZero);
        var timerText = Format.Duration(elapsedMs);
        var tokensText = $"{(Mode == SpinnerMode.Requesting ? Figures.UpArrow : Figures.DownArrow)} {Format.Number(leaderTokens)} tokens";
        var thinkingText = ThinkingText(thinking, elapsedMs);

        var availableSpace = columns - (glimmerWidth + 2) - 5;
        var wantsTimerAndTokens = Verbose || elapsedMs > ShowTokensAfterMs;
        var showThinking = thinkingText != null && availableSpace > StringWidth.Of(thinkingText);
        if (!showThinking && thinkingText != null && thinking is ThinkingState.Active { EffortSuffix: { Length: > 0 } } && availableSpace > ThinkingBareWidth)
        {
            thinkingText = "思考中";
            showThinking = true;
        }

        var usedAfterThinking = showThinking && thinkingText != null ? StringWidth.Of(thinkingText) + 3 : 0;
        var showTimer = wantsTimerAndTokens && availableSpace > usedAfterThinking + StringWidth.Of(timerText);
        var usedAfterTimer = usedAfterThinking + (showTimer ? StringWidth.Of(timerText) + 3 : 0);
        var showTokens = wantsTimerAndTokens && leaderTokens > 0 && availableSpace > usedAfterTimer + StringWidth.Of(tokensText);

        var thinkingOnly = showThinking && thinking is ThinkingState.Active && string.IsNullOrEmpty(SpinnerSuffix) && !showTimer && !showTokens;
        var parts = new List<(string Text, int StyleId)>();
        if (!string.IsNullOrEmpty(SpinnerSuffix))
        {
            parts.Add((SpinnerSuffix, dim));
        }

        // 工具执行倒计时 part（TASK079 — bash/powershell 限时工具运行中，剩余秒数逐帧递减；
        // 到 0 显示 0s 直至 ToolResult/TurnInterrupted 清除 — 用户据此知道何时自动中断/何时 esc 打断）
        if (_toolCountdownEndMs is long endMs)
        {
            var remaining = Math.Max(0, (long)Math.Round((endMs - WallNowMs) / 1000.0, MidpointRounding.AwayFromZero));
            parts.Add(($"{ToolCountdownLabel} 剩余 {remaining}s", dim));
        }

        if (showTimer)
        {
            parts.Add((timerText, dim));
        }

        if (showTokens)
        {
            parts.Add((tokensText, dim));
        }

        if (showThinking && thinkingText != null)
        {
            var styleId = thinking is ThinkingState.Active && !ReducedMotion
                ? screen.Styles.GetOrAdd(new TextStyle { Foreground = ThinkingShimmerColor(theme, elapsedMs) })
                : dim;
            parts.Add((thinkingOnly ? $"({thinkingText})" : thinkingText, styleId));
        }

        return new StatusRow(parts, thinkingOnly);
    }

    /// <summary>elapsed：暂停中冻结到 PauseStartMs，否则墙钟差值（减累计暂停）。</summary>
    private long ElapsedMs() =>
        PauseStartMs is long pause ? pause - LoadingStartMs - TotalPausedMs : WallNowMs - LoadingStartMs - TotalPausedMs;

    /// <summary>思考 shimmer 色：3s 延迟后 2s 周期正弦；阈值后经琥珀因子把灰端点向 Warning/WarningShimmer 暖化（TASK418）。</summary>
    private Color ThinkingShimmerColor(Theme theme, long elapsedMs) =>
        ThinkingShimmerColor(theme, AnimTimeMs, elapsedMs, ThinkingPhasePhrasesEnabled != 0);

    /// <summary>思考 shimmer 色纯函数（internal 供测试直测灰→Warning 区间；animTimeMs 驱动正弦相位，elapsedMs 驱动琥珀暖化）。</summary>
    internal static Color ThinkingShimmerColor(Theme theme, long animTimeMs, long elapsedMs, bool phaseEnabled)
    {
        var opacity = animTimeMs < ThinkingDelayMs
            ? 0
            : (Math.Sin((animTimeMs - ThinkingDelayMs) / 1000.0 * Math.PI * 2 / ThinkingGlowPeriodS) + 1) / 2;
        var amber = phaseEnabled ? AmberWarm(elapsedMs) : 0.0;
        var inactive = SpinnerMath.Interpolate(ThinkingInactive, theme.Warning, amber);
        var shimmer = SpinnerMath.Interpolate(ThinkingInactiveShimmer, theme.WarningShimmer, amber);
        return SpinnerMath.Interpolate(inactive, shimmer, opacity);
    }

    /// <summary>琥珀暖化因子：阈值前为 0；之后在 StallFadeMs 窗口内线性升到 1（平滑过渡，不突变）。</summary>
    private static double AmberWarm(long elapsedMs)
    {
        if (elapsedMs <= ThinkingAmberAfterMs)
        {
            return 0;
        }

        var over = elapsedMs - ThinkingAmberAfterMs;
        return Math.Min(1.0, over / SpinnerMath.StallFadeMs);
    }

    /// <summary>思考文本（Active → 分档短语+后缀；ThoughtFor → "已思考 Ns"；Off → null）。</summary>
    private static string? ThinkingText(ThinkingState thinking, long elapsedMs) => thinking switch
    {
        ThinkingState.Active active => ThinkingPhasePhrase(elapsedMs) + active.EffortSuffix,
        ThinkingState.ThoughtFor thought => $"已思考 {Math.Max(1L, (long)Math.Round(thought.DurationMs / 1000.0, MidpointRounding.AwayFromZero))}s",
        _ => null,
    };

    /// <summary>Active 档短语（总开关开时按 elapsed 三档；关档退回旧短语「思考中」）。</summary>
    private static string ThinkingPhasePhrase(long elapsedMs) =>
        ThinkingPhasePhrase(elapsedMs, ThinkingPhasePhrasesEnabled != 0);

    /// <summary>分档短语纯函数（internal 供测试直测开关二值与边界）：&lt;deep 思考中 / [deep,long) 思考更多中 / ≥long 仍在思考。</summary>
    internal static string ThinkingPhasePhrase(long elapsedMs, bool phaseEnabled)
    {
        if (!phaseEnabled || elapsedMs < ThinkingDeepAfterMs)
        {
            return "思考中";
        }

        return elapsedMs < ThinkingLongAfterMs ? "思考更多中" : "仍在思考";
    }
}
