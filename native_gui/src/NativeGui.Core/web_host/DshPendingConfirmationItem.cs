namespace JoinCode.Gui.WebHost;

/// <summary>单条待确认项（参数已由队列脱敏，可直接投影到前端）。</summary>
internal sealed class DshPendingConfirmationItem {
    /// <summary>票据 ID。</summary>
    public string Id { get; set; } = "";
    /// <summary>发起票据的后台代理 ID（主线程为 null）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AgentId { get; set; }
    /// <summary>待执行工具名。</summary>
    public string ToolName { get; set; } = "";
    /// <summary>权限管道给出的确认原因。</summary>
    public string Reason { get; set; } = "";
    /// <summary>脱敏后的参数快照。</summary>
    public Dictionary<string, JsonElement> Arguments { get; set; } = new(StringComparer.Ordinal);
    /// <summary>登记时间（Unix 毫秒）。</summary>
    public long CreatedAt { get; set; }
}
