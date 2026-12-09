namespace JoinCode.Gui.WebHost;

/// <summary>会话列表元数据投影</summary>
internal sealed class DshSessionListMetadata {
    /// <summary>是否空白会话</summary>
    public bool Blank { get; set; }
    /// <summary>最后一次用户提问时间（毫秒时间戳，null = 未知）</summary>
    public long? LastPromptAt { get; set; }
}
