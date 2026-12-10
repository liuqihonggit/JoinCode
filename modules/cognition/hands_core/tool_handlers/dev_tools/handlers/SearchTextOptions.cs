namespace Tools.Handlers;

/// <summary>
/// search_text 工具选项 — 在文件内容中搜索文本
/// </summary>
public sealed record SearchTextOptions {
    /// <summary>搜索的文本模式（正则）</summary>
    [McpToolParameter("The text pattern (regex) to search for in file contents")]
    public required string Pattern { get; init; }

    /// <summary>搜索目录，默认为当前工作目录</summary>
    [McpToolParameter("The directory to search in. If not specified, the current working directory will be used.", Required = false)]
    public string? Path { get; init; }
}
