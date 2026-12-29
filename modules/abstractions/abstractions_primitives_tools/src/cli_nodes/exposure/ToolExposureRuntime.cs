namespace JoinCode.Abstractions.Tools;

/// <summary>工具暴露门控的运行期信号快照（ADR 0266）— 纯数据，供 <see cref="EffectiveTools"/> 判定门控。</summary>
/// <param name="Now">判定时刻（UTC）。</param>
/// <param name="Epoch">进程起点（UTC）；无触发门控的 <see cref="ToolExposureGate.WithinTimeWindow"/> 以此为窗口起点。</param>
/// <param name="ErrorActive">最近一次工具调用是否失败（失败置位，成功清除）。</param>
/// <param name="LastErrorAt">最近一次失败时刻（UTC）。</param>
/// <param name="PointerInjected">上下文地图检索已启用且已注入 map 指针（等价 DSG084 recall_map 条件）。</param>
/// <param name="PointerInjectedAt">首次注入 map 指针的时刻（UTC）。</param>
/// <param name="AiSlashEnabled">AI 主动斜杠入口已开启（等价 DSG084 slash_call 条件）。</param>
public sealed record ToolExposureSignal(
    DateTimeOffset Now,
    DateTimeOffset Epoch,
    bool ErrorActive,
    DateTimeOffset? LastErrorAt,
    bool PointerInjected,
    DateTimeOffset? PointerInjectedAt,
    bool AiSlashEnabled);

/// <summary>
/// 工具暴露门控的运行期信号源（ADR 0266）— 仅在统一执行出口 <c>PermissionAwareToolExecutor</c>
/// 写入错误信号；无锁（<see cref="Volatile"/>），进程级（与 <see cref="JccContextMapRuntime"/> 同粒度）。
/// </summary>
public static class ToolExposureRuntime {
    private static readonly long s_epochTicks = DateTimeOffset.UtcNow.UtcTicks;
    private static long s_lastErrorAtTicks;
    private static int s_errorActive;
    private static string? s_lastErrorToolId;

    /// <summary>进程起点（UTC）。</summary>
    public static DateTimeOffset Epoch => new(s_epochTicks, TimeSpan.Zero);

    /// <summary>最近一次工具调用是否失败。</summary>
    public static bool ErrorActive => Volatile.Read(ref s_errorActive) != 0;

    /// <summary>最近一次失败时刻（UTC）；从未失败为 null。</summary>
    public static DateTimeOffset? LastErrorAt {
        get {
            var ticks = Volatile.Read(ref s_lastErrorAtTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>最近一次失败的工具 id；从未失败为 null。</summary>
    public static string? LastErrorToolId => Volatile.Read(ref s_lastErrorToolId);

    /// <summary>记录一次工具调用结果 — 失败置位错误信号并刷新失败时刻，成功清除错误信号。</summary>
    /// <param name="toolId">工具 id。</param>
    /// <param name="isError">是否失败。</param>
    public static void RecordToolResult(string toolId, bool isError) {
        if (isError) {
            Volatile.Write(ref s_lastErrorToolId, toolId);
            Volatile.Write(ref s_lastErrorAtTicks, DateTimeOffset.UtcNow.UtcTicks);
            Volatile.Write(ref s_errorActive, 1);
        } else {
            Volatile.Write(ref s_errorActive, 0);
        }
    }

    /// <summary>抓取当前运行期信号快照。</summary>
    /// <returns>信号快照。</returns>
    public static ToolExposureSignal Capture() {
        var pointerInjected = JccAiContextMapMode.Retrieval && JccContextMapRuntime.PointerInjected;
        return new ToolExposureSignal(
            Now: DateTimeOffset.UtcNow,
            Epoch: Epoch,
            ErrorActive: ErrorActive,
            LastErrorAt: LastErrorAt,
            PointerInjected: pointerInjected,
            PointerInjectedAt: pointerInjected ? JccContextMapRuntime.PointerInjectedAt : null,
            AiSlashEnabled: JccAiContextMapMode.AiSlashEnabled);
    }

    /// <summary>复位错误信号（测试与隔离场景用）。</summary>
    public static void Reset() {
        Volatile.Write(ref s_lastErrorToolId, (string?)null);
        Volatile.Write(ref s_lastErrorAtTicks, 0);
        Volatile.Write(ref s_errorActive, 0);
    }
}