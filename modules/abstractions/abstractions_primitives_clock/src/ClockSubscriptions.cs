namespace JoinCode.Abstractions.Clock;

/// <summary>
/// <see cref="IActiveRuntimeClock.SuspendedDetected"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// </summary>
public static class ClockSubscriptions {

    /// <summary>订阅睡眠/挂起检测事件。</summary>
    public static IDisposable SubscribeSuspendedDetected(this IActiveRuntimeClock clock, Action<TimeSpan> handler) {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：IActiveRuntimeClock 对外事件暂保留，内部统一以 token 订阅
        clock.SuspendedDetected += handler;
        return new SubscriptionDisposable(() => clock.SuspendedDetected -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>轻量取消凭证 — 时钟项目为低层契约，不能反向引用 Abstractions.Primitives.Utils。</summary>
    private sealed class SubscriptionDisposable(Action unsubscribe) : IDisposable {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose() {
            var action = System.Threading.Interlocked.Exchange(ref _unsubscribe, null);
            action?.Invoke();
        }
    }
}
