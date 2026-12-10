namespace Services.Lsp.Internal;

/// <summary>
/// LSP 服务器错误事件参数
/// </summary>
public sealed partial class LspServerErrorEventArgs : EventArgs {
    /// <summary>错误异常</summary>
    public required Exception Error { get; init; }
    /// <summary>服务器名称</summary>
    public required string ServerName { get; init; }
}
