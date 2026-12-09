namespace Services.Lsp;

/// <summary>
/// LSP 服务器配置 — 描述如何启动并初始化一个 LSP 服务器进程
/// </summary>
public sealed record LspServerConfig {
    /// <summary>语言标识符（如 "csharp"、"python"）</summary>
    public required string LanguageId { get; init; }
    /// <summary>启动 LSP 服务器的命令行可执行文件路径</summary>
    public required string Command { get; init; }
    /// <summary>传给 LSP 服务器的命令行参数列表</summary>
    public List<string> Arguments { get; init; } = new();
    /// <summary>initialize 请求的 initializationOptions 字段</summary>
    public Dictionary<string, JsonElement> InitializationOptions { get; init; } = new();
    /// <summary>
    /// 工作目录 — LSP 服务器进程的 CWD，同时用于 initialize 的 rootUri。
    /// 为 null 时回退到当前进程的 CWD。
    /// </summary>
    public string? WorkingDirectory { get; init; }
}
