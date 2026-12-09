namespace JoinCode.Gui.WebHost;

/// <summary>单条设置编辑操作</summary>
internal sealed class DshSettingsOp {
    /// <summary>set 或 unset</summary>
    public string Op { get; set; } = "";
    /// <summary>路径段</summary>
    public List<string> Path { get; set; } = [];
    /// <summary>set 的值（unset 操作不携带；缺失即拒绝该操作）</summary>
    public JsonElement? Value { get; set; }
}
