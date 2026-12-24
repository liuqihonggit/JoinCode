namespace JoinCode.Gui.WebHost;

/// <summary>session/create 参数（workspaceId 与 cwd 二选一，都省略时用进程工作目录）</summary>
internal sealed class DshSessionCreateArgs {
    /// <summary>目标工作区（优先于 cwd）</summary>
    public WorkspaceId? WorkspaceId { get; set; }
    /// <summary>工作目录</summary>
    public string? Cwd { get; set; }
    /// <summary>指定会话 ID（省略则生成）</summary>
    public string? SessionId { get; set; }
    /// <summary>代理预设（省略则 standard）</summary>
    public string? AgentPreset { get; set; }
}
