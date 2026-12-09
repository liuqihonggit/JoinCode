namespace Core.Configuration;

/// <summary>
/// 极简 settings.yml DTO — P8 树状骨架的主入口，只含 current.profile 指针 + 全局开关。
/// <para>vendor 和 searchProviders 节点不内联 — 按约定从 providers_llm/ 和 providers_search/ 子文件夹加载。</para>
/// </summary>
public sealed class MinimalSettingsJson {
    /// <summary>初始化空的 MinimalSettingsJson 实例</summary>
    public MinimalSettingsJson() { }

    /// <summary>当前激活的供应商预设名指针 — 对应 providers_llm/{name}/ 子文件夹</summary>
    [JsonPropertyName("current")]
    public MinimalCurrentSettings? Current { get; init; }

    /// <summary>是否在启动时自动从远程拉取各供应商模型列表 — 默认 true</summary>
    [JsonPropertyName("autoFetchModels")]
    public bool AutoFetchModels { get; init; } = true;

    /// <summary>更新源配置 — 控制自动更新行为（ADR 0064）</summary>
    [JsonPropertyName("update")]
    public UpdateSourceConfig? Update { get; init; }
}
