namespace Core.Configuration;

/// <summary>settings.json 的 <c>current.subAgent.archive</c> 节点</summary>
public sealed class SubAgentArchiveSettings {
    /// <summary>落盘文件保留天数（0 = 不清理）</summary>
    [JsonPropertyName("retentionDays")]
    public int? RetentionDays { get; init; }
}
