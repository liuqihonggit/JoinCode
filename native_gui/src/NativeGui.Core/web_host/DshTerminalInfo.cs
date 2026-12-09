namespace JoinCode.Gui.WebHost;

/// <summary>终端元数据（DSH WebTerminalInfo）</summary>
internal sealed class DshTerminalInfo {
    /// <summary>终端 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>所用 shell</summary>
    public DshTerminalShellProfile Shell { get; set; } = new();
    /// <summary>显示标题</summary>
    public string Title { get; set; } = "";
    /// <summary>工作目录</summary>
    public string Cwd { get; set; } = "";
    /// <summary>列数</summary>
    public int Cols { get; set; }
    /// <summary>行数</summary>
    public int Rows { get; set; }
    /// <summary>running / exited / failed</summary>
    public string State { get; set; } = "running";
    /// <summary>退出码（运行中为 null）</summary>
    public int? ExitCode { get; set; }
    /// <summary>失败原因（无错误时省略字段：DSH 前端以 undefined 判定无错，null 会渲染成“终端错误：null”）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; set; }
    /// <summary>当前持有写权限的 attachments</summary>
    public string? ControllerId { get; set; }
}
