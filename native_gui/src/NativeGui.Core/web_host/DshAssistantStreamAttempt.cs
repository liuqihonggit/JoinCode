namespace JoinCode.Gui.WebHost;

/// <summary>进行中的助手尝试（基线里的可重建状态）</summary>
internal sealed class DshAssistantStreamAttempt {
    /// <summary>尝试身份（start/end 帧共用）</summary>
    public string AttemptId { get; set; } = "";
    /// <summary>该尝试开始时的持久游标（之后的帧都属于这条消息）</summary>
    public long StartedAfterSeq { get; set; }
    /// <summary>轮次号</summary>
    public int Turn { get; set; }
    /// <summary>步骤号</summary>
    public int Step { get; set; }
    /// <summary>下一条 chunk 帧的序号（前端据此校验不跳号）</summary>
    public int NextIndex { get; set; }
    /// <summary>已收到的 chunk 记录（供前端展开重建，不含 revision）</summary>
    public List<DshAssistantStreamRecord> Stream { get; set; } = [];
}
