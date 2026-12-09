namespace JoinCode.Gui.WebHost;

/// <summary>单条文件变更（version 与 absent 互斥 — 删除无版本）</summary>
internal sealed class DshFileChange {
    /// <summary>绝对路径</summary>
    public string AbsolutePath { get; set; } = "";
    /// <summary>新版本（size-mtime 合成；删除时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Version { get; set; }
    /// <summary>是否已删除（删除事件为 true）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Absent { get; set; }
}
