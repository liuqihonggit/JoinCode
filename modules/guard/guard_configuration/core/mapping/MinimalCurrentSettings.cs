namespace Core.Configuration;

/// <summary>
/// 极简 current 节点 — 只含 profile 指针，其他偏好字段从 current/ 子文件夹加载。
/// </summary>
public sealed class MinimalCurrentSettings {
    /// <summary>当前激活的供应商预设名 — 对应 providers_llm/{name}/ 子文件夹</summary>
    [JsonPropertyName("profile")]
    public string? Profile { get; init; }
}
