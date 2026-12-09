namespace JoinCode.Gui.WebHost;

/// <summary>密钥字段标记</summary>
internal sealed class DshSettingsSecretFlag {
    /// <summary>字段路径段</summary>
    public List<string> Path { get; set; } = [];
    /// <summary>是否已设置</summary>
    public bool Set { get; set; }
}
