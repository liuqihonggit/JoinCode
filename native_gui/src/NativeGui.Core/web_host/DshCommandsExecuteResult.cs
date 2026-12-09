namespace JoinCode.Gui.WebHost;

/// <summary>commands/execute 响应 — commandId + 成败结果</summary>
internal sealed class DshCommandsExecuteResult {
    /// <summary>命令标识</summary>
    public string CommandId { get; set; } = "";
    /// <summary>执行结果</summary>
    public DshCommandOutcome Result { get; set; } = new();
}
