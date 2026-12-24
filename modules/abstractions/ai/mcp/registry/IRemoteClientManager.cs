namespace JoinCode.Abstractions.Mcp.Registry;

public interface IRemoteClientManager : IAsyncDisposable {
    event EventHandler<ToolsListChangedEventArgs>? ToolsListChanged;
    event EventHandler<ResourcesListChangedEventArgs>? ResourcesListChanged;
    event EventHandler<PromptsListChangedEventArgs>? PromptsListChanged;

    /// <summary>
    /// 引导完成通知事件 — 当 MCP 服务器发送 notifications/elicitation_complete 通知时触发
    /// （对齐基准侧 system/elicitation_complete 事件；URL 模式 elicitation 完成后服务器确认）
    /// </summary>
    event EventHandler<ElicitationCompleteEventArgs>? ElicitationCompleteReceived;

    /// <summary>注册远程客户端。</summary>
    /// <param name="clientId">客户端标识。</param>
    /// <param name="client">MCP 客户端。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task RegisterClientAsync(ClientId clientId, IMcpClient client, CancellationToken cancellationToken = default);

    /// <summary>注销远程客户端。</summary>
    /// <param name="clientId">客户端标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<bool> UnregisterClientAsync(ClientId clientId, CancellationToken cancellationToken = default);

    /// <summary>获取指定客户端。</summary>
    /// <param name="clientId">客户端标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IMcpClient?> GetClientAsync(ClientId clientId, CancellationToken cancellationToken = default);

    /// <summary>获取所有客户端。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IReadOnlyDictionary<ClientId, IMcpClient>> GetAllClientsAsync(CancellationToken cancellationToken = default);

    /// <summary>同步指定客户端的工具列表。</summary>
    /// <param name="clientId">客户端标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<RemoteToolsSyncResult> SyncToolsAsync(ClientId clientId, CancellationToken cancellationToken = default);

    /// <summary>同步指定客户端的资源列表。</summary>
    /// <param name="clientId">客户端标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<OperationResult<IReadOnlyList<string>>> SyncResourcesAsync(ClientId clientId, CancellationToken cancellationToken = default);

    /// <summary>同步指定客户端的提示列表。</summary>
    /// <param name="clientId">客户端标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<OperationResult<IReadOnlyList<string>>> SyncPromptsAsync(ClientId clientId, CancellationToken cancellationToken = default);

    /// <summary>获取客户端数量。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<int> GetClientCountAsync(CancellationToken cancellationToken = default);

    /// <summary>清空所有客户端。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    Task ClearAllClientsAsync(CancellationToken cancellationToken = default);

    /// <summary>清空缓存。</summary>
    void ClearCache();
}
