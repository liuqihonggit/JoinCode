namespace Services.Lsp.Internal;

/// <summary>
/// LSP 实例配置 — 定义 LSP 进程的启动参数与连接选项
/// </summary>
public sealed partial class LspInstanceConfig {
    /// <summary>服务器名称 — 唯一标识</summary>
    public required string Name { get; init; }
    /// <summary>语言标识 — 如 "csharp"、"python"</summary>
    public required string LanguageId { get; init; }
    /// <summary>启动命令 — LSP 进程的可执行路径</summary>
    public required string Command { get; init; }
    /// <summary>命令行参数</summary>
    public List<string> Arguments { get; init; } = [];
    /// <summary>环境变量</summary>
    public Dictionary<string, string> Environment { get; init; } = [];
    /// <summary>工作目录 — null 使用进程当前目录</summary>
    public string? WorkingDirectory { get; init; }
    /// <summary>启动超时 — null 使用默认值</summary>
    public TimeSpan? StartupTimeout { get; init; }
    /// <summary>最大重启次数 — null 使用默认值 3</summary>
    public int? MaxRestarts { get; init; }
    /// <summary>文件扩展名到语言标识的映射</summary>
    public Dictionary<string, string> ExtensionToLanguage { get; init; } = [];
}
