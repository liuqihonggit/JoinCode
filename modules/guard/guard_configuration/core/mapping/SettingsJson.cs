namespace Core.Configuration;

/// <summary>
/// settings.json 强类型 — 顶层只有 vendor 和 current 两个分支
/// vendor: 供应商预设字典（键为供应商名，值为 provider/model/endpoint 组合）
/// current: 当前正在使用的运行时配置（包含 profile 指针 + 所有偏好设置）
/// </summary>
public sealed class SettingsJson {
    /// <summary>初始化空的 SettingsJson 实例</summary>
    public SettingsJson() { }

    /// <summary>
    /// 供应商预设 — 命名的供应商/模型/端点组合，用户通过 current.profile 或 --vendor 切换
    /// 键: 供应商名（如 "test-provider"），值: 预设配置
    /// </summary>
    [JsonPropertyName("vendor")]
    public Dictionary<string, ProfileSettings> Vendor { get; init; } = [];

    /// <summary>
    /// 当前正在使用的运行时配置 — 包含 profile 指针和所有偏好设置
    /// </summary>
    [JsonPropertyName("current")]
    public CurrentSettings? Current { get; init; }

    /// <summary>
    /// 是否在启动时自动从远程拉取各供应商模型列表 — 默认 true。false 时跳过拉取（离线环境）。
    /// </summary>
    [JsonPropertyName("autoFetchModels")]
    public bool AutoFetchModels { get; init; } = true;

    /// <summary>
    /// 更新源配置 — 控制自动更新行为（ADR 0064）
    /// </summary>
    [JsonPropertyName("update")]
    public UpdateSourceConfig? Update { get; init; }

    /// <summary>
    /// 搜索供应商预设 — 命名的搜索供应商配置（TASK054）。
    /// <para>键: 供应商名（如 "tavily"、"serper"），值: API KEY 环境变量名 + 优先级 + 启用状态</para>
    /// <para>与 vendor 分离 — search ≠ LLM，语义独立，apiKeyEnvVar 模式复用</para>
    /// </summary>
    [JsonPropertyName("searchProviders")]
    public Dictionary<string, SearchProviderProfileSettings> SearchProviders { get; init; } = [];

    /// <summary>
    /// 合并两个 SettingsJson（低优先级 + 高优先级）
    /// vendor 字典合并（高优先级覆盖同键），current 递归合并
    /// searchProviders 字典合并（高优先级覆盖同键）
    /// </summary>
    public static SettingsJson Merge(SettingsJson? baseSettings, SettingsJson? overrideSettings) {
        if (baseSettings is null) return overrideSettings ?? new SettingsJson();
        if (overrideSettings is null) return baseSettings;

        return new SettingsJson {
            Vendor = MergeVendorDictionaries(baseSettings.Vendor, overrideSettings.Vendor) ?? [],
            Current = CurrentSettings.Merge(baseSettings.Current, overrideSettings.Current),
            AutoFetchModels = overrideSettings.AutoFetchModels,
            Update = overrideSettings.Update ?? baseSettings.Update,
            SearchProviders = MergeSearchProviderDictionaries(baseSettings.SearchProviders, overrideSettings.SearchProviders) ?? [],
        };
    }

    /// <summary>
    /// 尝试获取当前激活的供应商预设 — 从 current.profile 指向 vendor 字典的键
    /// </summary>
    /// <param name="profile">命中的供应商预设</param>
    /// <returns>找到返回 true</returns>
    public bool TryGetActiveProfile([NotNullWhen(true)] out ProfileSettings? profile) {
        profile = null;
        if (Current is null || string.IsNullOrEmpty(Current.Profile)) return false;
        if (Vendor is null || !Vendor.TryGetValue(Current.Profile, out var found)) return false;
        profile = found;
        return true;
    }

    private static Dictionary<string, ProfileSettings>? MergeVendorDictionaries(
        Dictionary<string, ProfileSettings>? baseDict,
        Dictionary<string, ProfileSettings>? overrideDict) {
        if (baseDict is null && overrideDict is null) return null;
        if (baseDict is null) return overrideDict;
        if (overrideDict is null) return baseDict;

        var result = new Dictionary<string, ProfileSettings>(baseDict, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overrideDict) {
            if (result.TryGetValue(key, out var baseProfile)) {
                result[key] = MergeProfileSettings(baseProfile, value);
            } else {
                result[key] = value;
            }
        }

        return result;
    }

    /// <summary>
    /// 字段级合并 ProfileSettings — override 中非 null 字段覆盖 base，null 字段保留 base 值。
    /// 防止子文件(config.json)整体替换 settings.json 中的 vendor 配置。
    /// </summary>
    private static ProfileSettings MergeProfileSettings(ProfileSettings baseProfile, ProfileSettings overrideProfile) {
        return new ProfileSettings {
            Provider = overrideProfile.Provider ?? baseProfile.Provider,
            Protocol = overrideProfile.Protocol ?? baseProfile.Protocol,
            Model = overrideProfile.Model ?? baseProfile.Model,
            Endpoint = overrideProfile.Endpoint ?? baseProfile.Endpoint,
            ApiKeyEnvVar = overrideProfile.ApiKeyEnvVar ?? baseProfile.ApiKeyEnvVar,
            // 空/缺失都视为「不覆盖」：override 若显式写了 models: null，.Count 会抛 NullReferenceException，
            // 整个 settings 加载退化为空层（真机上表现为配置全丢 + 一条 Failed to load settings 警告）
            Models = overrideProfile.Models is { Count: > 0 } ? overrideProfile.Models : baseProfile.Models,
            ModelsEndpoint = overrideProfile.ModelsEndpoint ?? baseProfile.ModelsEndpoint,
        };
    }

    private static Dictionary<string, SearchProviderProfileSettings>? MergeSearchProviderDictionaries(
        Dictionary<string, SearchProviderProfileSettings>? baseDict,
        Dictionary<string, SearchProviderProfileSettings>? overrideDict) {
        if (baseDict is null && overrideDict is null) return null;
        if (baseDict is null) return overrideDict;
        if (overrideDict is null) return baseDict;

        var result = new Dictionary<string, SearchProviderProfileSettings>(baseDict, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overrideDict)
            result[key] = value;

        return result;
    }
}
