namespace JoinCode.Gui.WebHost;

/// <summary>job/follow 输出帧</summary>
internal sealed class DshJobOutputFrame {
    /// <summary>固定 output</summary>
    public string Type { get; set; } = "output";
    /// <summary>新增块</summary>
    public List<DshJobChunk> Chunks { get; set; } = [];
    /// <summary>下一块的绝对偏移</summary>
    public long Next { get; set; }
    /// <summary>本帧有丢失</summary>
    public bool? Lossy { get; set; }
}
