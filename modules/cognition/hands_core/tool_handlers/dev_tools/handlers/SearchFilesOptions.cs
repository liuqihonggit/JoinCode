namespace Tools.Handlers;

/// <summary>
/// search_files 工具选项 — 按 glob 模式查找文件
/// </summary>
public sealed record SearchFilesOptions {
    /// <summary>匹配文件的 glob 模式，如 **/*.cs, *.json</summary>
    [McpToolParameter("The glob pattern to match files, e.g. **/*.cs, *.json")]
    public required string Pattern { get; init; }

    /// <summary>搜索目录，默认为当前工作目录</summary>
    [McpToolParameter("The directory to search in. If not specified, the current working directory will be used.", Required = false)]
    public string? Path { get; init; }
}
