namespace JoinCode.Abstractions.State;

/// <summary>
/// MCP 状态
/// </summary>
public sealed record McpState {
    /// <summary>
    /// 已连接的 MCP 服务器
    /// </summary>
    public ImmutableList<McpServerState> Servers { get; init; } = ImmutableList<McpServerState>.Empty;

    /// <summary>
    /// 可用工具列表
    /// </summary>
    public ImmutableList<string> AvailableTools { get; init; } = ImmutableList<string>.Empty;

    /// <summary>
    /// 可用资源列表
    /// </summary>
    public ImmutableHamT<string, ImmutableList<string>> AvailableResources { get; init; } = ImmutableHamT<string, ImmutableList<string>>.Empty;

    /// <summary>
    /// 插件重连密钥（用于触发重新连接）
    /// </summary>
    public int PluginReconnectKey { get; init; }
}
