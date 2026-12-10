namespace JoinCode.Abstractions.Interfaces;

public sealed record FileEditResult {
    /// <summary>获取文件路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>获取被替换的旧字符串。</summary>
    public required string OldString { get; init; }
    /// <summary>获取替换后的新字符串。</summary>
    public required string NewString { get; init; }
    /// <summary>获取原始文件内容。</summary>
    public required string OriginalContent { get; init; }
    /// <summary>获取更新后的文件内容。</summary>
    public required string UpdatedContent { get; init; }
    /// <summary>获取替换次数。</summary>
    public required int ReplaceCount { get; init; }
    /// <summary>获取一个值，指示编辑是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 结构化诊断信息 — 匹配失败时填充，GUI 可分区域渲染。
    /// </summary>
    public ToolDiagnostic? Diagnostic { get; init; }

    /// <summary>
    /// 结构化 Patch — 对齐 TS FileEditOutput.structuredPatch
    /// 由 StructuredPatchGenerator 从 OriginalContent/UpdatedContent 生成
    /// </summary>
    public IEnumerable<StructuredPatchHunk> StructuredPatch { get; init; } = Array.Empty<StructuredPatchHunk>();

    /// <summary>创建编辑成功结果。</summary>
    public static FileEditResult SuccessResult(
        string filePath,
        string oldString,
        string newString,
        string originalContent,
        string updatedContent,
        int replaceCount,
        IEnumerable<StructuredPatchHunk>? structuredPatch = null)
        => new() {
            FilePath = filePath,
            OldString = oldString,
            NewString = newString,
            OriginalContent = originalContent,
            UpdatedContent = updatedContent,
            ReplaceCount = replaceCount,
            Success = true,
            StructuredPatch = structuredPatch ?? []
        };

    /// <summary>创建编辑失败结果（错误消息）。</summary>
    public static FileEditResult FailureResult(string filePath, string oldString, string newString, string errorMessage)
        => new() {
            FilePath = filePath,
            OldString = oldString,
            NewString = newString,
            OriginalContent = string.Empty,
            UpdatedContent = string.Empty,
            ReplaceCount = 0,
            Success = false,
            ErrorMessage = errorMessage
        };

    /// <summary>创建编辑失败结果（结构化诊断）。</summary>
    public static FileEditResult FailureResult(string filePath, string oldString, string newString, ToolDiagnostic diagnostic)
        => new() {
            FilePath = filePath,
            OldString = oldString,
            NewString = newString,
            OriginalContent = string.Empty,
            UpdatedContent = string.Empty,
            ReplaceCount = 0,
            Success = false,
            ErrorMessage = diagnostic.FormattedMessage,
            Diagnostic = diagnostic
        };
}
