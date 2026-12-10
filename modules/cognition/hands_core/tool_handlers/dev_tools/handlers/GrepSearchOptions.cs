namespace Tools.Handlers;

/// <summary>
/// Grep 搜索选项参数
/// </summary>
public sealed record GrepSearchOptions {
    /// <summary>搜索文件内容的正则表达式模式</summary>
    [McpToolParameter("The regular expression pattern to search for in file contents")]
    public required string Pattern { get; init; }

    /// <summary>搜索的文件或目录路径，默认为当前工作目录</summary>
    [McpToolParameter("File or directory to search in. Defaults to current working directory.", Required = false)]
    public string? Path { get; init; }

    /// <summary>过滤文件的 glob 模式（如 "*.js", "*.{ts,tsx}"），对应 rg --glob</summary>
    [McpToolParameter("Glob pattern to filter files (e.g. \"*.js\", \"*.{ts,tsx}\") - maps to rg --glob", Required = false)]
    public string? Glob { get; init; }

    /// <summary>输出模式: content/files_with_matches/count，默认 files_with_matches</summary>
    [McpToolParameter("Output mode: \"content\" shows matching lines (supports -A/-B/-C context, -n line numbers, head_limit), \"files_with_matches\" shows file paths (supports head_limit), \"count\" shows match counts (supports head_limit). Defaults to \"files_with_matches\".", Required = false, DefaultValue = "files_with_matches")]
    public string OutputMode { get; init; } = "files_with_matches";

    /// <summary>是否大小写不敏感（rg -i）</summary>
    [McpToolParameter("Case insensitive search (rg -i)", Required = false, DefaultValue = "false", Aliases = ["-i"])]
    public bool CaseInsensitive { get; init; } = false;

    /// <summary>是否启用多行模式（rg -U --multiline-dotall）</summary>
    [McpToolParameter("Enable multiline mode where . matches newlines and patterns can span lines (rg -U --multiline-dotall). Default: false.", Required = false, DefaultValue = "false")]
    public bool Multiline { get; init; } = false;

    /// <summary>文件类型过滤（rg --type），如 js/py/rust/go/java</summary>
    [McpToolParameter("File type to search (rg --type). Common types: js, py, rust, go, java, etc. More efficient than include for standard file types.", Required = false, Aliases = ["type"])]
    public string? FileType { get; init; }

    /// <summary>匹配行前显示的行数（rg -B），仅 content 模式有效</summary>
    [McpToolParameter("Number of lines to show before each match (rg -B). Requires output_mode: \"content\", ignored otherwise.", Required = false, Aliases = ["-B"])]
    public int? Before { get; init; }

    /// <summary>匹配行后显示的行数（rg -A），仅 content 模式有效</summary>
    [McpToolParameter("Number of lines to show after each match (rg -A). Requires output_mode: \"content\", ignored otherwise.", Required = false, Aliases = ["-A"])]
    public int? After { get; init; }

    /// <summary>匹配行前后显示的行数（rg -C），仅 content 模式有效</summary>
    [McpToolParameter("Number of lines to show before and after each match (rg -C). Requires output_mode: \"content\", ignored otherwise.", Required = false, Aliases = ["-C"])]
    public int? Context { get; init; }

    /// <summary>是否显示行号（rg -n），仅 content 模式有效，默认 true</summary>
    [McpToolParameter("Show line numbers in output (rg -n). Requires output_mode: \"content\", ignored otherwise. Defaults to true.", Required = false, DefaultValue = "true", Aliases = ["-n"])]
    public bool LineNumbers { get; init; } = true;

    /// <summary>限制输出前 N 行/条目，默认 250，0 表示不限</summary>
    [McpToolParameter("Limit output to first N lines/entries, equivalent to \"| head -N\". Works across all output modes. Defaults to 250 when unspecified. Pass 0 for unlimited.", Required = false)]
    public int? HeadLimit { get; init; }

    /// <summary>跳过前 N 行/条目后再应用 head_limit，默认 0</summary>
    [McpToolParameter("Skip first N lines/entries before applying head_limit, equivalent to \"| tail -n +N | head -N\". Works across all output modes. Defaults to 0.", Required = false)]
    public int? Offset { get; init; }
}
