namespace JoinCode.Gui.WebHost;

/// <summary>session/page 结果</summary>
internal sealed class DshSessionPageResult {
    /// <summary>历史记录（按 seq 升序）</summary>
    public List<DshSessionRecord> Records { get; set; } = [];
    /// <summary>是否还有更早的记录</summary>
    public bool HasMore { get; set; }
}
