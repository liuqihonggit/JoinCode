namespace JoinCode.Gui.WebHost;

/// <summary>会话引用候选（前端 chip 用 mention 作 ref、label 作显示名）</summary>
internal sealed class DshSessionReferenceCandidate {
    /// <summary>插入输入框的文本</summary>
    public string Mention { get; set; } = "";
    /// <summary>被引用的会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>显示名（无标题时退化为短会话 ID）</summary>
    public string Label { get; set; } = "";
    /// <summary>会话自定义标题（无标题时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisplayTitle { get; set; }
    /// <summary>会话工作目录（未知时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cwd { get; set; }
    /// <summary>是否与发起会话同一工作区</summary>
    public bool SameWorkspace { get; set; }
    /// <summary>会话创建时间（Unix 毫秒）</summary>
    public long CreatedAt { get; set; }
}
