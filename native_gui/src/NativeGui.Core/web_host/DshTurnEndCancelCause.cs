namespace JoinCode.Gui.WebHost;

/// <summary>轮次取消原因（`{kind:'user'}` 表示用户点了停止生成）</summary>
internal sealed class DshTurnEndCancelCause {
    /// <summary>取消来源（user / parent / hook / disposed / legacy）</summary>
    public string Kind { get; set; } = "user";
}
