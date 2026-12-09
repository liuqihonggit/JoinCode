namespace JoinCode.Gui.WebHost;

/// <summary>
/// 助手流基线（ADR 0147）：重连时前端据此重建「进行中尝试」已收到的文本，
/// <c>revision=0</c> 表示从未有过帧；有 <see cref="ActiveAttempt"/> 时后续帧必须从 <c>revision+1</c> 续上。
/// </summary>
internal sealed class DshAssistantStreamBaseline {
    /// <summary>流版本（单调递增，跨轮次不重置）</summary>
    public int Revision { get; set; }
    /// <summary>进行中的尝试（空闲时不下发该键）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshAssistantStreamAttempt? ActiveAttempt { get; set; }
}
