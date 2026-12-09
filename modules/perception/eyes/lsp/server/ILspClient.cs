namespace Services.Lsp;

/// <summary>
/// LSP 客户端接口 — 提供与 LSP 服务器交互的标准方法
/// </summary>
public interface ILspClient : IAsyncDisposable {
    /// <summary>是否已连接到 LSP 服务器</summary>
    bool IsConnected { get; }

    /// <summary>
    /// 连接并初始化 LSP 服务器
    /// </summary>
    /// <param name="config">LSP 服务器配置</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>连接成功返回 true，否则 false</returns>
    Task<bool> ConnectAsync(LspServerConfig config, CancellationToken cancellationToken = default);

    /// <summary>
    /// 断开与 LSP 服务器的连接
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    Task DisconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 通知 LSP 服务器打开了一个文档
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="languageId">语言标识符</param>
    /// <param name="content">文档全文内容</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>通知成功返回 true，否则 false</returns>
    Task<bool> OpenDocumentAsync(string filePath, string languageId, string content, CancellationToken cancellationToken = default);

    /// <summary>
    /// 跳转到定义
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="line">行号（0-based）</param>
    /// <param name="character">列号（0-based）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>定义位置列表</returns>
    Task<List<LspLocation>> GotoDefinitionAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 查找引用
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="line">行号（0-based）</param>
    /// <param name="character">列号（0-based）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>引用位置列表</returns>
    Task<List<LspLocation>> FindReferencesAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询悬停信息
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="line">行号（0-based）</param>
    /// <param name="character">列号（0-based）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>悬停结果，无结果时返回 null</returns>
    Task<LspHoverResult?> HoverAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取自动补全项
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="line">行号（0-based）</param>
    /// <param name="character">列号（0-based）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>补全项列表</returns>
    Task<List<LspCompletionItem>> GetCompletionsAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取文档符号列表
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文档符号列表</returns>
    Task<List<LspDocumentSymbol>> GetDocumentSymbolsAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// 搜索工作区符号
    /// </summary>
    /// <param name="query">符号查询字符串</param>
    /// <param name="workspacePath">工作区路径（可选）</param>
    /// <param name="serverName">服务器名称（可选）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>符号信息列表</returns>
    Task<List<LspSymbolInformation>> SearchWorkspaceSymbolsAsync(string query, string? workspacePath = null, string? serverName = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// 跳转到实现
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="line">行号（0-based）</param>
    /// <param name="character">列号（0-based）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>实现位置列表</returns>
    Task<List<LspLocation>> GotoImplementationAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 准备调用层次（获取调用层次入口项）
    /// </summary>
    /// <param name="filePath">文档文件路径</param>
    /// <param name="line">行号（0-based）</param>
    /// <param name="character">列号（0-based）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>调用层次项列表</returns>
    Task<List<LspCallHierarchyItem>> PrepareCallHierarchyAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询调用层次的入边（谁调用了此项）
    /// </summary>
    /// <param name="item">调用层次项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>入边调用列表</returns>
    Task<List<LspCallHierarchyIncomingCall>> CallHierarchyIncomingCallsAsync(LspCallHierarchyItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询调用层次的出边（此项调用了谁）
    /// </summary>
    /// <param name="item">调用层次项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>出边调用列表</returns>
    Task<List<LspCallHierarchyOutgoingCall>> CallHierarchyOutgoingCallsAsync(LspCallHierarchyItem item, CancellationToken cancellationToken = default);
}
