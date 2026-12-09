namespace Core.Bridge;

/// <summary>缓存清理结果数据</summary>
public sealed record CacheClearedData {
    /// <summary>是否已清理</summary>
    [JsonPropertyName("cleared")]
    public required bool Cleared { get; init; }
}
