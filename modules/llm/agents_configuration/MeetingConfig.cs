namespace Core.Agents;

/// <summary>
/// <c>meeting.json</c> 根节点 — 用户层配置，只填地址/模型/额度/环境变量名（DSG061 / ADR 0204）。
/// <para>纯数据载体，零 IO；校验由 <see cref="MeetingConfigValidator"/> 承担。</para>
/// </summary>
public sealed class MeetingConfig {
    /// <summary>会议名称（必填，同时作为团队名）。</summary>
    [JsonPropertyName("meeting_name")]
    public string? MeetingName { get; set; }

    /// <summary>发言模式：<c>free_chat</c> 或 <c>round_robin</c>（缺省 free_chat）。</summary>
    [JsonPropertyName("speaking_mode")]
    public string? SpeakingMode { get; set; }

    /// <summary>轮盘水位线阈值（缺省 3；新消息累积到此值提示需发言）。</summary>
    [JsonPropertyName("waterline")]
    public int? Waterline { get; set; }

    /// <summary>会议总池预算（USD，缺省 200）；成员级额度从中再受约束。</summary>
    [JsonPropertyName("budget_usd")]
    public decimal? BudgetUsd { get; set; }

    /// <summary>参会成员列表（至少 1 人）。</summary>
    [JsonPropertyName("members")]
    public List<MeetingMemberConfig> Members { get; set; } = [];
}

/// <summary>会议成员配置 — 一个成员一套模型与端点，可各自走不同反向代理。</summary>
public sealed class MeetingMemberConfig {
    /// <summary>成员 ID（必填，会议内唯一）。</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>角色（可选，如 <c>moderator</c>；群主/管理员判定沿用既有规则）。</summary>
    [JsonPropertyName("role")]
    public string? Role { get; set; }

    /// <summary>模型 ID（必填，如 <c>deepseek-chat</c>）。</summary>
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    /// <summary>供应商协议标识（必填，须命中 llm-providers 已启用节点）。</summary>
    [JsonPropertyName("provider")]
    public string? Provider { get; set; }

    /// <summary>API 端点（必填，<c>http(s)://host[:port]/path</c>，端口任意）。</summary>
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; set; }

    /// <summary>存放 API Key 的环境变量名（必填；禁止填密钥明文）。</summary>
    [JsonPropertyName("api_key_env")]
    public string? ApiKeyEnv { get; set; }

    /// <summary>成员级额度上限（USD）；null 表示只用会议总池。</summary>
    [JsonPropertyName("quota_usd")]
    public decimal? QuotaUsd { get; set; }
}
