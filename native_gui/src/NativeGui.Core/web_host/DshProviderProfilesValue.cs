namespace JoinCode.Gui.WebHost;

/// <summary><c>llm-deepseek</c> 命名空间值：供应商名 → 连接配置</summary>
internal sealed class DshProviderProfilesValue {
    /// <summary>供应商配置</summary>
    public Dictionary<string, DshProviderProfileValue> Profiles { get; set; } = new(StringComparer.Ordinal);
}
