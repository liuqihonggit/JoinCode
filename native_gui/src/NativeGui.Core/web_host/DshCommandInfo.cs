namespace JoinCode.Gui.WebHost;

/// <summary>commands/list 条目（前端以 /{name} 组装命令行）</summary>
internal sealed class DshCommandInfo {
    /// <summary>命令名（无 / 前缀）</summary>
    public string Name { get; set; } = "";
    /// <summary>描述</summary>
    public string Description { get; set; } = "";
    /// <summary>输入提示（可选）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshCommandInputInfo? Input { get; set; }
}
