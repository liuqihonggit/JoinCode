namespace JoinCode.Gui.WebHost;

/// <summary>terminal/environment 结果</summary>
internal sealed class DshTerminalEnvironmentResult {
    /// <summary>会话工作目录</summary>
    public string Cwd { get; set; } = "";
    /// <summary>单次输入字节上限</summary>
    public int MaxInputBytes { get; set; } = 64 * 1024;
    /// <summary>最大列数</summary>
    public int MaxCols { get; set; } = 500;
    /// <summary>最大行数</summary>
    public int MaxRows { get; set; } = 200;
    /// <summary>保留的回滚行数</summary>
    public int Scrollback { get; set; } = 5000;
}
