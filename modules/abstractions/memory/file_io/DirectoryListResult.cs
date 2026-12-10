namespace JoinCode.Abstractions.Interfaces;

public sealed record DirectoryListResult {
    /// <summary>获取目录路径。</summary>
    public required string DirectoryPath { get; init; }
    /// <summary>获取文件列表。</summary>
    public required IReadOnlyList<FileEntry> Files { get; init; }
    /// <summary>获取子目录列表。</summary>
    public required IReadOnlyList<DirectoryEntry> Directories { get; init; }
    /// <summary>获取一个值，指示列目录是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 结构化诊断信息 — 列目录失败时填充。
    /// </summary>
    public ToolDiagnostic? Diagnostic { get; init; }

    /// <summary>创建列目录成功结果。</summary>
    public static DirectoryListResult SuccessResult(
        string directoryPath,
        IReadOnlyList<FileEntry> files,
        IReadOnlyList<DirectoryEntry> directories)
        => new() {
            DirectoryPath = directoryPath,
            Files = files,
            Directories = directories,
            Success = true
        };

    /// <summary>创建列目录失败结果（错误消息）。</summary>
    public static DirectoryListResult FailureResult(string directoryPath, string errorMessage)
        => new() {
            DirectoryPath = directoryPath,
            Files = Array.Empty<FileEntry>(),
            Directories = Array.Empty<DirectoryEntry>(),
            Success = false,
            ErrorMessage = errorMessage
        };

    /// <summary>创建列目录失败结果（结构化诊断）。</summary>
    public static DirectoryListResult FailureResult(string directoryPath, ToolDiagnostic diagnostic)
        => new() {
            DirectoryPath = directoryPath,
            Files = Array.Empty<FileEntry>(),
            Directories = Array.Empty<DirectoryEntry>(),
            Success = false,
            ErrorMessage = diagnostic.FormattedMessage,
            Diagnostic = diagnostic
        };
}
