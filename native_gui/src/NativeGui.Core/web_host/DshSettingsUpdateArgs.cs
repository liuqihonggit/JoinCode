namespace JoinCode.Gui.WebHost;

/// <summary>settings/update 参数：按顶层字段补丁合并命名空间</summary>
internal sealed class DshSettingsUpdateArgs {
    /// <summary>命名空间键</summary>
    public string Ns { get; set; } = "";
    /// <summary>字段补丁（值为 null 表示删除该字段）</summary>
    public JsonElement Patch { get; set; }
    /// <summary>调用方读到的 revision；提供则做乐观并发校验</summary>
    public int? ExpectedRevision { get; set; }
}
