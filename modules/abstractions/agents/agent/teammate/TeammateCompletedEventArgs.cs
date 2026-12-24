namespace Core.Scheduling.Tasks;

/// <summary>
/// teammate 完成事件参数 — teammate 正常完成或被终止时触发，供 GUI 移除子会话卡片/补足结果。
/// </summary>
public sealed class TeammateCompletedEventArgs : EventArgs {
    /// <summary>teammate 唯一标识。</summary>
    public required TeammateId TeammateId { get; init; }
    /// <summary>任务描述。</summary>
    public required string Task { get; init; }
    /// <summary>teammate 输出内容,可选。</summary>
    public string? Output { get; init; }
    /// <summary>是否成功完成。</summary>
    public bool IsSuccess { get; init; }
    /// <summary>错误信息,失败时填充。</summary>
    public string? Error { get; init; }
    /// <summary>对话轮次计数。</summary>
    public int TurnCount { get; init; }
}
