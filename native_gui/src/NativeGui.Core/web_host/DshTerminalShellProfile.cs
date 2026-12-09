namespace JoinCode.Gui.WebHost;

/// <summary>shell 配置（path + 参数 + 显示名）</summary>
internal sealed class DshTerminalShellProfile {
    /// <summary>可执行文件绝对路径</summary>
    public string Path { get; set; } = "";
    /// <summary>启动参数</summary>
    public List<string> Args { get; set; } = [];
    /// <summary>显示名</summary>
    public string Name { get; set; } = "";
}
