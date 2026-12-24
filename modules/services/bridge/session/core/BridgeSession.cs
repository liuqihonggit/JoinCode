namespace Core.Bridge;

/// <summary>
/// Bridge 会话模型 - 表示一个远程 Bridge 会话
/// 对标 TS 原版的 Session 类型
/// </summary>
public sealed class BridgeSession {
    /// <summary>会话唯一标识</summary>
    [JsonPropertyName("sessionId")]
    public required SessionId SessionId { get; init; }

    /// <summary>客户端标识</summary>
    [JsonPropertyName("clientId")]
    public required ClientId ClientId { get; init; }

    /// <summary>会话创建时间（UTC）</summary>
    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>最后活跃时间（UTC）</summary>
    [JsonPropertyName("lastActiveAt")]
    public required DateTimeOffset LastActiveAt { get; set; }

    private volatile BridgeSessionStatus _status = BridgeSessionStatus.Active;
    /// <summary>会话状态</summary>
    [JsonPropertyName("status")]
    public required BridgeSessionStatus Status {
        get => _status;
        set => _status = value;
    }

    /// <summary>会话元数据</summary>
    [JsonPropertyName("metadata")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string> Metadata { get; init; } = [];
}
