namespace Tools.Handlers;

/// <summary>
/// SearchCodebase 工具选项 — 在代码库中搜索指定查询
/// </summary>
public sealed record SearchCodebaseOptions {
    /// <summary>自然语言查询或正则模式</summary>
    [McpToolParameter("Natural language query or regex pattern to search the codebase")]
    public required string Query { get; init; }

    /// <summary>搜索目录，默认为当前工作目录</summary>
    [McpToolParameter("The directory to search in. If not specified, the current working directory will be used.", Required = false)]
    public string? Path { get; init; }
}
