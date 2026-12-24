namespace JoinCode.App.Builder;

/// <summary>Hub 服务端模型列表响应 DTO（用于从 jcchub.exe /v1/models 解析）。</summary>
public sealed class HubModelsResponse {
    /// <summary>模型列表。</summary>
    [JsonPropertyName("data")]
    public List<HubModelInfo> Data { get; init; } = [];
}

/// <summary>Hub 服务端模型信息 DTO。</summary>
public sealed class HubModelInfo {
    /// <summary>模型名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>所属 Provider。</summary>
    [JsonPropertyName("provider")]
    public string Provider { get; init; } = string.Empty;

    /// <summary>上下文窗口大小。</summary>
    [JsonPropertyName("context_window")]
    public int ContextWindow { get; init; }

    /// <summary>该模型所属供应商当前是否有可用凭据（旧版 Hub 缺省 true）。</summary>
    [JsonPropertyName("available")]
    public bool Available { get; init; } = true;
}

/// <summary>Agent 注册请求 DTO。</summary>
public sealed class HubAgentRegisterRequest {
    /// <summary>Agent 标识符。</summary>
    [JsonPropertyName("agent_id")]
    public AgentId AgentId { get; init; } = AgentId.Empty;

    /// <summary>会话标识符。</summary>
    [JsonPropertyName("session_id")]
    public SessionId SessionId { get; init; } = SessionId.Empty;

    /// <summary>Agent 能力列表。</summary>
    [JsonPropertyName("capabilities")]
    public List<string> Capabilities { get; init; } = [];
}

/// <summary>Agent 注销请求 DTO。</summary>
public sealed class HubAgentUnregisterRequest {
    /// <summary>Agent 标识符。</summary>
    [JsonPropertyName("agent_id")]
    public AgentId AgentId { get; init; } = AgentId.Empty;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(HubModelsResponse))]
[JsonSerializable(typeof(HubAgentRegisterRequest))]
[JsonSerializable(typeof(HubAgentUnregisterRequest))]
public partial class HubModelsJsonContext : JsonSerializerContext;
