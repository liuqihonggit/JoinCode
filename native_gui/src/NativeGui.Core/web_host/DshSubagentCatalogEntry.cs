namespace JoinCode.Gui.WebHost;

/// <summary>子代理实例目录条目（实例目录含已完成条目；运行态由前端另查会话状态）</summary>
internal sealed class DshSubagentCatalogEntry {
    /// <summary>子代理实例 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>创建时间（Unix 毫秒）</summary>
    public long CreatedAt { get; set; }
    /// <summary>实例模式（one-shot / continuable / unknown — 引擎后台代理为一次性）</summary>
    public string Mode { get; set; } = "one-shot";
    /// <summary>显示名（可选）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; set; }
}
