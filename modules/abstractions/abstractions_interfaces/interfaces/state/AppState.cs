namespace JoinCode.Abstractions.State;

/// <summary>
/// 应用全局状态定义
/// 参考 TS 原版 AppState 设计，包含所有需要响应式的状态
/// </summary>
public sealed record AppState {
    /// <summary>
    /// 当前会话状态
    /// </summary>
    public SessionState Session { get; init; } = new();

    /// <summary>
    /// Agent 状态集合
    /// </summary>
    public ImmutableHamT<string, AgentState> Agents { get; init; } = ImmutableHamT<string, AgentState>.Empty;

    /// <summary>
    /// 任务状态集合
    /// </summary>
    public ImmutableHamT<string, TaskState> Tasks { get; init; } = ImmutableHamT<string, TaskState>.Empty;

    /// <summary>
    /// 配置状态
    /// </summary>
    public ConfigState Config { get; init; } = new();

    /// <summary>
    /// UI 状态
    /// </summary>
    public UiState Ui { get; init; } = new();

    /// <summary>
    /// MCP 服务器连接状态
    /// </summary>
    public McpState Mcp { get; init; } = new();

    /// <summary>
    /// Bridge 连接状态
    /// </summary>
    public BridgeState Bridge { get; init; } = new();

    /// <summary>
    /// 权限状态
    /// </summary>
    public PermissionState Permission { get; init; } = new();

    /// <summary>
    /// 获取默认状态
    /// </summary>
    public static AppState Default => new();
}
