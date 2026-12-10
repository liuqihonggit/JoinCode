namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 服务配置
/// </summary>
public sealed record LspServiceConfig {
    /// <summary>
    /// 服务器类型
    /// </summary>
    public required LspServerType ServerType { get; init; }

    /// <summary>
    /// 启动命令
    /// </summary>
    public required string Command { get; init; }

    /// <summary>
    /// 启动参数
    /// </summary>
    public List<string> Arguments { get; init; } = new();

    /// <summary>
    /// 关联的文件扩展名
    /// </summary>
    public List<string> FileExtensions { get; init; } = new();
}
