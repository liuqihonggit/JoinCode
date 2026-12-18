namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// <see cref="IConfigurationService.SettingChanged"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>消费方使用 <c>using var token = configService.SubscribeSettingChanged(handler);</c>，禁止直接 <c>+= / -=</c>。</para>
/// </summary>
public static class ConfigurationServiceSubscriptions {

    /// <summary>订阅配置项变更事件。</summary>
    public static IDisposable SubscribeSettingChanged(this IConfigurationService service, EventHandler<SettingChangeEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 IConfigurationService 事件无法立即删除，由本类统一桥接 token
        service.SettingChanged += handler;
        return new Unsubscriber(() => service.SettingChanged -= handler);
#pragma warning restore JCC9313
    }
}
