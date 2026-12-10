namespace JoinCode.Abstractions.Interfaces;

public sealed record FileWriteResult {
    /// <summary>获取文件路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>获取写入的内容。</summary>
    public required string Content { get; init; }
    /// <summary>获取操作类型。</summary>
    public required string Operation { get; init; }
    /// <summary>获取原始文件内容。</summary>
    public string? OriginalContent { get; init; }
    /// <summary>获取一个值，指示写入是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 结构化诊断信息 — 写入失败时填充。
    /// </summary>
    public ToolDiagnostic? Diagnostic { get; init; }

    /// <summary>
    /// 结构化 Patch — 对齐 TS FileWriteOutput.structuredPatch
    /// 更新文件时从 OriginalContent/Content 生成，创建文件时为空数组
    /// </summary>
    public IEnumerable<StructuredPatchHunk> StructuredPatch { get; init; } = Array.Empty<StructuredPatchHunk>();

    /// <summary>创建写入成功结果。</summary>
    public static FileWriteResult SuccessResult(
        string filePath,
        string content,
        string operation,
        string? originalContent = null,
        IEnumerable<StructuredPatchHunk>? structuredPatch = null)
        => new() {
            FilePath = filePath,
            Content = content,
            Operation = operation,
            OriginalContent = originalContent,
            Success = true,
            StructuredPatch = structuredPatch ?? []
        };

    /// <summary>创建写入失败结果（错误消息）。</summary>
    public static FileWriteResult FailureResult(string filePath, string errorMessage)
        => new() {
            FilePath = filePath,
            Content = string.Empty,
            Operation = string.Empty,
            Success = false,
            ErrorMessage = errorMessage
        };

    /// <summary>创建写入失败结果（结构化诊断）。</summary>
    public static FileWriteResult FailureResult(string filePath, ToolDiagnostic diagnostic)
        => new() {
            FilePath = filePath,
            Content = string.Empty,
            Operation = string.Empty,
            Success = false,
            ErrorMessage = diagnostic.FormattedMessage,
            Diagnostic = diagnostic
        };
}
