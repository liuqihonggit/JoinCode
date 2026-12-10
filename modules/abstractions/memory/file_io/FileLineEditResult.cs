namespace JoinCode.Abstractions.Interfaces;

public sealed record FileLineEditResult {
    /// <summary>获取文件路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>获取起始行号。</summary>
    public required int StartLine { get; init; }
    /// <summary>获取结束行号。</summary>
    public required int EndLine { get; init; }
    /// <summary>获取原始内容。</summary>
    public required string OriginalContent { get; init; }
    /// <summary>获取新内容。</summary>
    public required string NewContent { get; init; }
    /// <summary>获取更新后的文件内容。</summary>
    public required string UpdatedFileContent { get; init; }
    /// <summary>获取替换的行数。</summary>
    public required int ReplacedLinesCount { get; init; }
    /// <summary>获取一个值，指示编辑是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 结构化诊断信息 — 失败时填充。
    /// </summary>
    public ToolDiagnostic? Diagnostic { get; init; }

    /// <summary>创建行号编辑成功结果。</summary>
    public static FileLineEditResult SuccessResult(
        string filePath,
        int startLine,
        int endLine,
        string originalContent,
        string newContent,
        string updatedFileContent,
        int replacedLinesCount)
        => new() {
            FilePath = filePath,
            StartLine = startLine,
            EndLine = endLine,
            OriginalContent = originalContent,
            NewContent = newContent,
            UpdatedFileContent = updatedFileContent,
            ReplacedLinesCount = replacedLinesCount,
            Success = true
        };

    /// <summary>创建行号编辑失败结果（错误消息）。</summary>
    public static FileLineEditResult FailureResult(
        string filePath,
        int startLine,
        int endLine,
        string errorMessage)
        => new() {
            FilePath = filePath,
            StartLine = startLine,
            EndLine = endLine,
            OriginalContent = string.Empty,
            NewContent = string.Empty,
            UpdatedFileContent = string.Empty,
            ReplacedLinesCount = 0,
            Success = false,
            ErrorMessage = errorMessage
        };

    /// <summary>创建行号编辑失败结果（结构化诊断）。</summary>
    public static FileLineEditResult FailureResult(
        string filePath,
        int startLine,
        int endLine,
        ToolDiagnostic diagnostic)
        => new() {
            FilePath = filePath,
            StartLine = startLine,
            EndLine = endLine,
            OriginalContent = string.Empty,
            NewContent = string.Empty,
            UpdatedFileContent = string.Empty,
            ReplacedLinesCount = 0,
            Success = false,
            ErrorMessage = diagnostic.FormattedMessage,
            Diagnostic = diagnostic
        };
}
