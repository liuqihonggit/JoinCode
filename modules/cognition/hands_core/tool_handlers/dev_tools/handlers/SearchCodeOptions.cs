namespace Tools.Handlers;

/// <summary>
/// search_code 工具选项 — 在代码文件中搜索指定查询
/// </summary>
public sealed record SearchCodeOptions {
    /// <summary>搜索查询（正则模式）</summary>
    [McpToolParameter("The search query (regex pattern) to find in code files")]
    public required string Query { get; init; }

    /// <summary>搜索目录，默认为当前工作目录</summary>
    [McpToolParameter("The directory to search in. If not specified, the current working directory will be used.", Required = false)]
    public string? Path { get; init; }
}
