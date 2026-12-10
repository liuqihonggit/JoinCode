namespace JoinCode.Abstractions.Interfaces;

public sealed record FileReadResult {
    /// <summary>获取文件路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>获取文件内容。</summary>
    public required string Content { get; init; }
    /// <summary>获取读取的行数。</summary>
    public required int NumLines { get; init; }
    /// <summary>获取起始行号。</summary>
    public required int StartLine { get; init; }
    /// <summary>获取文件总行数。</summary>
    public required int TotalLines { get; init; }
    /// <summary>获取一个值，指示读取是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 结构化诊断信息 — 读取失败时填充，GUI 可分区域渲染。
    /// </summary>
    public ToolDiagnostic? Diagnostic { get; init; }

    /// <summary>创建读取成功结果。</summary>
    public static FileReadResult SuccessResult(string filePath, string content, int numLines, int startLine, int totalLines)
        => new() {
            FilePath = filePath,
            Content = content,
            NumLines = numLines,
            StartLine = startLine,
            TotalLines = totalLines,
            Success = true
        };

    /// <summary>创建读取失败结果（错误消息）。</summary>
    public static FileReadResult FailureResult(string filePath, string errorMessage)
        => new() {
            FilePath = filePath,
            Content = string.Empty,
            NumLines = 0,
            StartLine = 0,
            TotalLines = 0,
            Success = false,
            ErrorMessage = errorMessage
        };

    /// <summary>创建读取失败结果（结构化诊断）。</summary>
    public static FileReadResult FailureResult(string filePath, ToolDiagnostic diagnostic)
        => new() {
            FilePath = filePath,
            Content = string.Empty,
            NumLines = 0,
            StartLine = 0,
            TotalLines = 0,
            Success = false,
            ErrorMessage = diagnostic.FormattedMessage,
            Diagnostic = diagnostic
        };
}
