namespace NativeTui.Core.Repl;

/// <summary>渲染协作体 — 主题/视图/Spinner/样式池/时钟/组合器/输出/转录/用量/状态栏等渲染侧协作对象的单一持有者。</summary>
internal sealed class ReplRenderCollaborators {
    /// <summary>当前渲染主题。</summary>
    public Theme Theme { get; set; } = ThemeSelection.Resolve(null);
    /// <summary>REPL 视图。</summary>
    public ReplView View { get; } = new();
    /// <summary>Spinner 项（TASK427：ReducedMotion 随全局降低动态开关初始化）。</summary>
    public SpinnerItem Spinner { get; } = new() { Message = string.Empty, Hidden = true, ReducedMotion = TuiMotion.ReducedMotionEnabled };
    /// <summary>样式池。</summary>
    public StylePool Pool { get; } = new();
    /// <summary>渲染时钟。</summary>
    public Stopwatch Clock { get; } = Stopwatch.StartNew();
    /// <summary>内联组合器。</summary>
    public InlineComposer InlineComposer { get; } = new(NativeTui.Core.Repl.HyperlinkEmitter.IsHyperlinkSupported());
    /// <summary>终端视口探测器（仅 Windows）。</summary>
    public TerminalViewportProbe? ViewportProbe { get; } = OperatingSystem.IsWindows() ? new() : null;
    /// <summary>帧组合器。</summary>
    public FrameComposer Composer { get; } = new(
        TerminalCapabilities.IsSynchronizedOutputSupported(),
        NativeTui.Core.Repl.HyperlinkEmitter.IsHyperlinkSupported());
    /// <summary>令牌用量跟踪器。</summary>
    public TokenUsageTracker TokenUsage { get; } = new();
    /// <summary>命令用量记忆。</summary>
    public CommandUsageMemory CommandUsage { get; set; } = new();
    /// <summary>终端模式重申器。</summary>
    public TerminalModeReasserter ModeReasserter { get; } = new(5000);
    /// <summary>建议列表渲染组件。</summary>
    public SuggestionBox SuggestionBox { get; } = new();
}
