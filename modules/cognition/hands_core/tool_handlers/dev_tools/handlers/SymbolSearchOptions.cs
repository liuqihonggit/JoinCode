namespace Tools.Handlers;

/// <summary>
/// symbol_search 工具选项 — 搜索符号定义（class/interface/struct/enum/method 等）
/// </summary>
public sealed record SymbolSearchOptions {
    /// <summary>要搜索的符号名称（如类名、方法名）</summary>
    [McpToolParameter("The symbol name to search for (e.g. class name, method name)")]
    public required string Symbol { get; init; }

    /// <summary>搜索目录，默认为当前工作目录</summary>
    [McpToolParameter("The directory to search in. If not specified, the current working directory will be used.", Required = false)]
    public string? Path { get; init; }
}
