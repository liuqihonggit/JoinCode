namespace JoinCode.Gui.WebHost;

/// <summary>待确认收件箱列表（pendingConfirmations/list 结果）。</summary>
internal sealed class DshPendingConfirmationList {
    /// <summary>队列是否可用（引擎未就绪时为 false）。</summary>
    public bool Available { get; set; }
    /// <summary>不可用/为空时的引导文案（可用且为空时省略）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; set; }
    /// <summary>待确认项（按登记时间升序）。</summary>
    public List<DshPendingConfirmationItem> Items { get; set; } = [];
}
