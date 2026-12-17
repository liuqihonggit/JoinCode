namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 通用订阅取消凭证 — 持有一个取消回调，Dispose 时执行一次且幂等。
/// <para>
/// 用于事件/消息订阅的 token 生命周期管理（ADR 0219）：
/// <c>public IDisposable SubscribeXxx(Handler handler) => new Unsubscriber(() => _handlers -= handler);</c>
/// 调用方通过 <c>using var token = publisher.SubscribeXxx(Handler);</c> 或字段持有，
/// 在作用域结束 / 宿主 Dispose 时自动取消订阅。实现使用 <see cref="Interlocked.Exchange{T}(ref T, T)"/>
/// 保证多线程下重复 Dispose 只执行一次。
/// </para>
/// </summary>
public sealed class Unsubscriber : IDisposable {
    private Action? _unsubscribe;

    /// <summary>
    /// 创建订阅取消凭证。
    /// </summary>
    /// <param name="unsubscribe">取消订阅动作；Dispose 时执行一次。</param>
    public Unsubscriber(Action unsubscribe) {
        ArgumentNullException.ThrowIfNull(unsubscribe);
        _unsubscribe = unsubscribe;
    }

    /// <summary>
    /// 执行取消订阅回调；重复调用无副作用。
    /// </summary>
    public void Dispose() {
        var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
        unsubscribe?.Invoke();
    }
}