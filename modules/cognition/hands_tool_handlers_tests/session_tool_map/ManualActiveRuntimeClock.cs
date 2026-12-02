namespace Hands.ToolHandlers.Tests;

/// <summary>
/// 测试用活跃时钟 — 只接受显式推进，便于构造"墙钟跳 3h、活跃仍是 0"的睡眠场景（ADR 0175）
/// </summary>
internal sealed class ManualActiveRuntimeClock : IActiveRuntimeClock {
    /// <inheritdoc />
    public TimeSpan Active { get; private set; }

    /// <inheritdoc />
    public TimeSpan Suspended { get; private set; }

    /// <inheritdoc />
    public int WallRollbacks { get; private set; }

    /// <inheritdoc />
    public TimeSpan LastGap { get; private set; }

    /// <inheritdoc />
    public event Action<TimeSpan>? SuspendedDetected;

    /// <inheritdoc />
    public TimeSpan Advance(TimeSpan expectedInterval) => TimeSpan.Zero;

    /// <summary>显式推进活跃时长</summary>
    /// <param name="delta">推进量</param>
    public void AdvanceBy(TimeSpan delta) {
        if (delta <= TimeSpan.Zero) return;
        Active += delta;
    }

    /// <summary>模拟一次睡眠/挂起缺口（只增挂起，不增活跃）</summary>
    /// <param name="gap">缺口时长</param>
    public void SimulateSuspend(TimeSpan gap) {
        Suspended += gap;
        LastGap = gap;
        SuspendedDetected?.Invoke(gap);
    }

    /// <summary>模拟一次墙钟回拨</summary>
    public void SimulateRollback() => WallRollbacks++;
}
