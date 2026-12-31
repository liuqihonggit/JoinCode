namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 服务接口 — 提供语言服务器查询能力。
/// 坐标口径:line/character 均为 LSP 协议 0-based 坐标;对外工具入参的 1-based 行号在调用方换算为 0-based 后再进入本接口。
/// 本批未将 line 替换为 LineOffset:position 是 line/character 成对坐标,character 列在本批没有对应值对象;
/// 成对封装留待后续 LspPosition 类型。
/// </summary>
public interface ILspService : IAsyncDisposable {
    /// <summary>
    /// 检查指定文件对应的 LSP 服务器是否可用（已安装且能启动）
    /// </summary>
    Task<bool> IsServerAvailableAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// 跳转到定义
    /// </summary>
    Task<List<LspLocation>> GotoDefinitionAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 查找引用
    /// </summary>
    Task<List<LspLocation>> FindReferencesAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 悬停提示
    /// </summary>
    Task<LspHoverResult?> HoverAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 代码补全
    /// </summary>
    Task<List<LspCompletionItem>> GetCompletionsAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 文档符号
    /// </summary>
    Task<List<LspDocumentSymbol>> GetDocumentSymbolsAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// 工作区符号搜索
    /// </summary>
    /// <param name="query">搜索查询</param>
    /// <param name="workspacePath">工作区路径（文件或目录），用于启动 LSP 服务器。为 null 时用当前工作目录。</param>
    /// <param name="serverName">显式指定 LSP 服务器名称（如 "csharp-ls"）。为 null 时动态寻址。</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<List<LspSymbolInformation>> SearchWorkspaceSymbolsAsync(string query, string? workspacePath = null, string? serverName = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// 跳转到实现
    /// </summary>
    Task<List<LspLocation>> GotoImplementationAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 准备调用层次
    /// </summary>
    Task<List<LspCallHierarchyItem>> PrepareCallHierarchyAsync(string filePath, int line, int character, CancellationToken cancellationToken = default);

    /// <summary>
    /// 传入调用
    /// </summary>
    Task<List<LspCallHierarchyIncomingCall>> CallHierarchyIncomingCallsAsync(LspCallHierarchyItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// 传出调用
    /// </summary>
    Task<List<LspCallHierarchyOutgoingCall>> CallHierarchyOutgoingCallsAsync(LspCallHierarchyItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// 关闭指定文件的客户端
    /// </summary>
    Task CloseClientAsync(string filePath, CancellationToken cancellationToken = default);
}
