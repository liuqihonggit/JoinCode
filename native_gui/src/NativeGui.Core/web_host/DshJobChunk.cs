namespace JoinCode.Gui.WebHost;

/// <summary>任务输出块</summary>
internal sealed class DshJobChunk {
    /// <summary>块首字节绝对偏移</summary>
    public long At { get; set; }
    /// <summary>块文本（原样）</summary>
    public string Text { get; set; } = "";
    /// <summary>stdout / stderr / log（自有引擎统一 log）</summary>
    public string? Channel { get; set; }
    /// <summary>此前字节已丢失</summary>
    public bool? GapBefore { get; set; }
}
