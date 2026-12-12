namespace NativeTui.Core.Repl;

/// <summary>
/// 建议态 — At/Shell 两组建议列表、选中索引与抑制 token 的单一状态源。
/// </summary>
/// <typeparam name="T">建议项类型。</typeparam>
internal sealed class SuggestionState<T> {
    /// <summary>当前建议列表；null = 未激活。</summary>
    public IReadOnlyList<T>? Items { get; set; }

    /// <summary>当前选中索引。</summary>
    public int Index { get; set; }

    /// <summary>已抑制的 At token（避免同一 token 反复弹出）；null = 未抑制 —
    /// 裸 @ 的 token 是空串，用空串当哨兵会把「未抑制」和「刚键入 @」判成同一状态。</summary>
    public string? SuppressedToken { get; set; }
}

/// <summary>
/// 屏幕缓冲 — 前后帧、空帧与覆盖帧的单一持有者。
/// </summary>
internal sealed class ScreenBuffers {
    /// <summary>当前帧。</summary>
    public Screen? Front { get; set; }

    /// <summary>下一帧（差分渲染写入）。</summary>
    public Screen? Back { get; set; }

    /// <summary>空白帧（清屏复用）。</summary>
    public Screen? BlankPrev { get; set; }

    /// <summary>覆盖帧（强制重绘）。</summary>
    public Screen? PrevOverride { get; set; }
}