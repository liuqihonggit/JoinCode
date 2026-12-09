namespace JoinCode.Gui.WebHost;

/// <summary>Cordis 面板停止/移除结果（严格 schema：成功或 plugin-missing 二选一）</summary>
internal sealed class DshCordisPanelActionResult {
    /// <summary>是否执行成功</summary>
    public bool Ok { get; set; }
    /// <summary>失败原因（plugin-missing）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }
    /// <summary>失败说明（面向用户）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; set; }
    /// <summary>移除时是否仍在运行（成功路径使用；本宿主不产生成功路径）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? WasRunning { get; set; }
}
