namespace Core.Configuration;

/// <summary>
/// 状态栏配置 — 对齐 TS 版 statusLine
/// </summary>
public sealed class StatusLineSettings {
    /// <summary>状态栏类型（如 command）</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>状态栏执行命令</summary>
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    /// <summary>状态栏内边距</summary>
    [JsonPropertyName("padding")]
    public int? Padding { get; init; }

    /// <summary>状态栏对齐方式（left/center/right/spread；缺省/非法回退 right）</summary>
    [JsonPropertyName("align")]
    public string? Align { get; init; }
}
