namespace Services.Lsp.Internal;

/// <summary>
/// LSP 服务器状态变更事件参数
/// </summary>
public sealed partial class LspServerStateChangedEventArgs : EventArgs {
    /// <summary>旧状态</summary>
    public required LspServerState OldState { get; init; }
    /// <summary>新状态</summary>
    public required LspServerState NewState { get; init; }
}
