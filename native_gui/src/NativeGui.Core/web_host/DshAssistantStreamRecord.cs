namespace JoinCode.Gui.WebHost;

/// <summary>尝试内的一条 chunk 记录（基线里只允许 chunk 形状）</summary>
internal sealed class DshAssistantStreamRecord {
    /// <summary>固定为 chunk</summary>
    public string Type { get; set; } = "chunk";
    /// <summary>产出时间（毫秒时间戳）</summary>
    public long Time { get; set; }
    /// <summary>delta 载荷（text-delta / reasoning-delta）</summary>
    public JsonElement Chunk { get; set; }
}
