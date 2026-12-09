namespace JoinCode.Gui.WebHost;

/// <summary>commands/execute 参数（位置参数 wire 平铺：agentId + line；attachments v1 不支持）</summary>
internal sealed class DshCommandsExecuteArgs {
    /// <summary>目标会话（scope agent）</summary>
    public string AgentId { get; set; } = "";
    /// <summary>命令行（如 /model deepseek-v4-pro）</summary>
    public string? Line { get; set; }
}
