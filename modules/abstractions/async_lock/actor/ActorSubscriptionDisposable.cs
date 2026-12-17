namespace Core.Utils;

/// <summary>轻量取消凭证 — AsyncLock 项目不依赖 Abstractions.Primitives.Utils 时使用。</summary>
internal sealed class ActorSubscriptionDisposable(Action unsubscribe) : IDisposable {
    private Action? _unsubscribe = unsubscribe;

    /// <summary>执行取消回调；重复调用无副作用。</summary>
    public void Dispose() {
        var action = Interlocked.Exchange(ref _unsubscribe, null);
        action?.Invoke();
    }
}