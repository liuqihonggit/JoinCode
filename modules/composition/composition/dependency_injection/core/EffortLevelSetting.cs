namespace Core.DependencyInjection;

/// <summary>
/// 努力级别通道的装配层实现（TASK151 §8.3）— 直接转发给 <see cref="IExecutionSettingsProvider"/>，
/// 不自己存值。
/// <para>不自己存值是硬要求：<c>/effort</c>、<c>/model</c>、<c>set_model</c> 与这里写的是同一份会话设置，
/// 各自缓存一份会立刻出现「界面显示 high、请求发 max」。</para>
/// </summary>
[Register(typeof(IEffortLevelSetting), ServiceLifetime.Singleton)]
public sealed class EffortLevelSetting : ServiceEntity, IEffortLevelSetting {
    private readonly IExecutionSettingsProvider? _settings;

    /// <summary>
    /// 初始化努力级别通道。
    /// </summary>
    /// <param name="settings">执行设置提供者（请求侧真正的读端）；未注册时降级为只读默认值。</param>
    public EffortLevelSetting(IExecutionSettingsProvider? settings = null) {
        _settings = settings;
    }

    /// <inheritdoc />
    public EffortLevel Current => _settings?.EffortLevel ?? EffortLevel.Auto;

    /// <inheritdoc />
    public void Set(EffortLevel level) {
        if (_settings is not null) _settings.EffortLevel = level;
    }
}
