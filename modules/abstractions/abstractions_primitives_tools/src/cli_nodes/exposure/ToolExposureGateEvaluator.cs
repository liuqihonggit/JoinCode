namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 门控求值器（ADR 0266）— 组合门控「同时满足」语义与窗口锚点的唯一判定点。
/// <para>
/// 只做纯计算（输入 <see cref="ToolExposureSpec"/> + <see cref="ToolExposureSignal"/> + 开关），
/// 不读进程开关、不抓实时信号；调用方（<see cref="ToolExposureAnnouncer"/> / <see cref="EffectiveTools"/>）负责注入。
/// </para>
/// </summary>
internal static class ToolExposureGateEvaluator {
    /// <summary>
    /// 判定单个工具的暴露门控是否打开（组合门控解释为「同时满足」）。
    /// <list type="bullet">
    /// <item><c>OnError</c>：子开关关闭或错误信号未置位（或无失败时刻）→ 关闭。</item>
    /// <item><c>OnContextMapPointer</c> / <c>OnAiSlashEnabled</c>：对应运行期条件不满足 → 关闭。</item>
    /// <item><c>WithinTimeWindow</c>：子开关打开时，窗口起点取触发门控的事件时刻（多个取最新；无触发门控取进程起点），
    /// 超过 <see cref="ToolExposureSpec.WindowSeconds"/>（缺省 <paramref name="defaultWindowSeconds"/>）→ 关闭。</item>
    /// </list>
    /// </summary>
    /// <param name="spec">工具暴露说明。</param>
    /// <param name="signal">运行期信号快照。</param>
    /// <param name="gateOnError">报错条件子开关是否打开。</param>
    /// <param name="gateTimeWindow">时间窗口条件子开关是否打开。</param>
    /// <param name="defaultWindowSeconds">未声明 window_seconds 时的默认窗口秒数。</param>
    /// <returns>门控打开返回 true。</returns>
    public static bool Evaluate(
        ToolExposureSpec spec,
        ToolExposureSignal signal,
        bool gateOnError,
        bool gateTimeWindow,
        int defaultWindowSeconds) {
        var gate = spec.Gate;
        if (gate == ToolExposureGate.Always)
            return true;

        if ((gate & ToolExposureGate.OnError) != 0) {
            if (!gateOnError || !signal.ErrorActive || signal.LastErrorAt is null)
                return false;
        }
        if ((gate & ToolExposureGate.OnContextMapPointer) != 0 && !signal.PointerInjected)
            return false;
        if ((gate & ToolExposureGate.OnAiSlashEnabled) != 0 && !signal.AiSlashEnabled)
            return false;

        if (gateTimeWindow && (gate & ToolExposureGate.WithinTimeWindow) != 0) {
            var anchor = ResolveAnchor(gate, signal);
            if (signal.Now - anchor > TimeSpan.FromSeconds(ResolveWindowSeconds(spec, defaultWindowSeconds)))
                return false;
        }
        return true;
    }

    /// <summary>窗口起点 — 取门控内各触发条件事件时刻的最新值；无触发条件时取进程起点。</summary>
    /// <param name="gate">门控组合。</param>
    /// <param name="signal">运行期信号快照。</param>
    /// <returns>窗口起点（UTC）。</returns>
    public static DateTimeOffset ResolveAnchor(ToolExposureGate gate, ToolExposureSignal signal) {
        DateTimeOffset? anchor = null;
        if ((gate & ToolExposureGate.OnError) != 0)
            anchor = Latest(anchor, signal.LastErrorAt);
        if ((gate & ToolExposureGate.OnContextMapPointer) != 0)
            anchor = Latest(anchor, signal.PointerInjectedAt ?? signal.Epoch);
        if ((gate & ToolExposureGate.OnAiSlashEnabled) != 0)
            anchor = Latest(anchor, signal.Epoch);
        return anchor ?? signal.Epoch;
    }

    /// <summary>生效窗口秒数 — 工具显式声明优先，缺省取参数默认值。</summary>
    /// <param name="spec">工具暴露说明。</param>
    /// <param name="defaultWindowSeconds">默认窗口秒数。</param>
    /// <returns>窗口秒数。</returns>
    public static int ResolveWindowSeconds(ToolExposureSpec spec, int defaultWindowSeconds) =>
        spec.WindowSeconds ?? defaultWindowSeconds;

    private static DateTimeOffset? Latest(DateTimeOffset? current, DateTimeOffset? candidate) =>
        candidate is null ? current : current is null || candidate > current ? candidate : current;
}