namespace Services.Lsp.Internal;

/// <summary>
/// LSP 服务器实例接口 — 管理单个 LSP 进程的生命周期与通信
/// </summary>
public interface ILspServerInstance : IAsyncDisposable {
    /// <summary>服务器名称</summary>
    string Name { get; }
    /// <summary>当前状态</summary>
    LspServerState State { get; }
    /// <summary>实例配置</summary>
    LspInstanceConfig Config { get; }
    /// <summary>上次错误 — null 表示无错误</summary>
    Exception? LastError { get; }
    /// <summary>是否健康 — 运行中且已连接</summary>
    bool IsHealthy { get; }

    /// <summary>错误发生事件</summary>
    event EventHandler<LspServerErrorEventArgs>? ErrorOccurred;
    /// <summary>状态变更事件</summary>
    event EventHandler<LspServerStateChangedEventArgs>? StateChanged;

    /// <summary>启动 LSP 服务器</summary>
    /// <param name="workingDirectory">工作目录 — null 使用配置默认值</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task StartAsync(string? workingDirectory = null, CancellationToken cancellationToken = default);
    /// <summary>停止 LSP 服务器</summary>
    /// <param name="cancellationToken">取消令牌</param>
    Task StopAsync(CancellationToken cancellationToken = default);
    /// <summary>重启 LSP 服务器</summary>
    /// <param name="cancellationToken">取消令牌</param>
    Task RestartAsync(CancellationToken cancellationToken = default);
    /// <summary>发送 JSON-RPC 请求并等待响应</summary>
    /// <param name="method">请求方法名</param>
    /// <param name="params">请求参数 — null 表示无参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>响应 JSON 节点 — null 表示无返回值</returns>
    Task<JsonNode?> SendRequestAsync(string method, object? @params, CancellationToken cancellationToken = default);
    /// <summary>发送 JSON-RPC 通知（无响应）</summary>
    /// <param name="method">通知方法名</param>
    /// <param name="params">通知参数 — null 表示无参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task SendNotificationAsync(string method, object? @params, CancellationToken cancellationToken = default);
    /// <summary>注册通知处理器</summary>
    /// <param name="method">通知方法名</param>
    /// <param name="handler">通知处理委托</param>
    void OnNotification(string method, Func<JsonNode?, CancellationToken, ValueTask> handler);
    /// <summary>注册请求处理器</summary>
    /// <param name="method">请求方法名</param>
    /// <param name="handler">请求处理委托 — 返回响应 JSON 节点</param>
    void OnRequest(string method, Func<string, JsonNode?, CancellationToken, ValueTask<JsonNode?>> handler);
}
