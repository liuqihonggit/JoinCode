namespace JoinCode.Gui.WebHost;

/// <summary>待确认结算结果。</summary>
internal sealed class DshPendingConfirmationResolveResult {
    /// <summary>是否至少结算一条。</summary>
    public bool Resolved { get; set; }
    /// <summary>剩余待确认条数。</summary>
    public int Remaining { get; set; }
    /// <summary>失败/批量结果的引导文案（成功单条结算时省略）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; set; }
}
