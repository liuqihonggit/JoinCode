namespace Core.Configuration;

/// <summary>
/// 供应商模型列表文件 — providers_llm/{name}/models.yml 的 DTO（TASK054 P6 物理拆分；ADR 0176 用户格式 YAML）。
/// <para>YAML 结构：models: [{ id: "...", displayName: "...", ... }]</para>
/// </summary>
public sealed class VendorModelsFile {
    /// <summary>模型列表</summary>
    [JsonPropertyName("models")]
    public List<ModelItemConfig> Models { get; init; } = [];
}
