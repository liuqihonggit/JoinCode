namespace JoinCode.Gui.WebHost;

/// <summary>terminal/create 的 request 体</summary>
internal sealed class DshTerminalCreateRequest {
    /// <summary>前端生成的终端 ID（1–128 位字母数字/下划线/连字符）</summary>
    public string Id { get; set; } = "";
    /// <summary>指定 shell（缺省 = 默认 shell）</summary>
    public string? ShellPath { get; set; }
    /// <summary>列数</summary>
    public int Cols { get; set; }
    /// <summary>行数</summary>
    public int Rows { get; set; }
}
