namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// <see cref="ProfileManager.ProfileSwitching"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// </summary>
public static class ProfileManagerSubscriptions {

    /// <summary>订阅 Profile 切换事件。</summary>
    public static IDisposable SubscribeProfileSwitching(
        this JoinCode.Abstractions.Composition.IProfileManager manager,
        Func<ResolvedProfile, ResolvedProfile, ValueTask> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：ProfileManager 对外事件暂保留，内部统一以 token 订阅
        manager.ProfileSwitching += handler;
        return new Unsubscriber(() => manager.ProfileSwitching -= handler);
#pragma warning restore JCC9313
    }
}
