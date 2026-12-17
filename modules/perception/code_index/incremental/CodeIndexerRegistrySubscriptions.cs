namespace JoinCode.CodeIndex;

/// <summary>
/// <see cref="ICodeIndexerRegistry"/> 仓库注册/注销事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// </summary>
public static class CodeIndexerRegistrySubscriptions {

    /// <summary>订阅仓库注册事件。</summary>
    public static IDisposable SubscribeRepoRegistered(this ICodeIndexerRegistry registry, EventHandler<RepoRegisteredEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(handler);
#pragma warning disable JCC9313 // 事件契约适配层：ICodeIndexerRegistry 对外事件暂保留，内部统一以 token 订阅
        registry.RepoRegistered += handler;
        return new Unsubscriber(() => registry.RepoRegistered -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅仓库注销事件。</summary>
    public static IDisposable SubscribeRepoUnregistered(this ICodeIndexerRegistry registry, EventHandler<RepoUnregisteredEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(handler);
#pragma warning disable JCC9313
        registry.RepoUnregistered += handler;
        return new Unsubscriber(() => registry.RepoUnregistered -= handler);
#pragma warning restore JCC9313
    }
}