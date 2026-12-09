namespace JoinCode.Gui.WebHost;

/// <summary>settings/replace 参数：整段替换命名空间</summary>
internal sealed class DshSettingsReplaceArgs {
    /// <summary>命名空间键</summary>
    public string Ns { get; set; } = "";
    /// <summary>新的整段值</summary>
    public JsonElement Section { get; set; }
    /// <summary>调用方读到的 revision；提供则做乐观并发校验</summary>
    public int? ExpectedRevision { get; set; }
}
