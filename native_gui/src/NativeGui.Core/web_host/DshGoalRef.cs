namespace JoinCode.Gui.WebHost;

/// <summary>目标引用（CAS 句柄：id + 期望 revision）</summary>
internal sealed class DshGoalRef {
    /// <summary>目标 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>期望版本（须与当前一致否则 conflict）</summary>
    public int Revision { get; set; }
}
