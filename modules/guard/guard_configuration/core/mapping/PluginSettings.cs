namespace Core.Configuration;

/// <summary>
/// 插件配置项 — 对齐 TS 版 PluginSettings
/// </summary>
public sealed class PluginSettings {
    /// <summary>是否启用该插件</summary>
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    /// <summary>插件自定义配置键值对</summary>
    [JsonPropertyName("config")]
    public Dictionary<string, string> Config { get; init; } = [];
}
