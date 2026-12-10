namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 文件元数据读取结果 — 对齐 TS: readFileSyncWithMetadata 返回值
/// </summary>
public sealed record FileMetadataResult {
    /// <summary>获取文件路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>获取文件内容。</summary>
    public required string Content { get; init; }
    /// <summary>
    /// 检测到的文件编码 — 对齐 TS: encoding (BufferEncoding)
    /// </summary>
    public required System.Text.Encoding Encoding { get; init; }
    /// <summary>
    /// 检测到的换行符类型 — "LF" 或 "CRLF"，对齐 TS: LineEndingType
    /// </summary>
    public required string LineEndings { get; init; }
    /// <summary>获取一个值，指示读取是否成功。</summary>
    public bool Success { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 结构化诊断信息 — 读取失败时填充。
    /// </summary>
    public ToolDiagnostic? Diagnostic { get; init; }

    /// <summary>创建元数据读取成功结果。</summary>
    public static FileMetadataResult SuccessResult(
        string filePath,
        string content,
        System.Text.Encoding encoding,
        string lineEndings)
        => new() {
            FilePath = filePath,
            Content = content,
            Encoding = encoding,
            LineEndings = lineEndings,
            Success = true
        };

    /// <summary>创建元数据读取失败结果（错误消息）。</summary>
    public static FileMetadataResult FailureResult(string filePath, string errorMessage)
        => new() {
            FilePath = filePath,
            Content = string.Empty,
            Encoding = System.Text.Encoding.UTF8,
            LineEndings = "LF",
            Success = false,
            ErrorMessage = errorMessage
        };

    /// <summary>创建元数据读取失败结果（结构化诊断）。</summary>
    public static FileMetadataResult FailureResult(string filePath, ToolDiagnostic diagnostic)
        => new() {
            FilePath = filePath,
            Content = string.Empty,
            Encoding = System.Text.Encoding.UTF8,
            LineEndings = "LF",
            Success = false,
            ErrorMessage = diagnostic.FormattedMessage,
            Diagnostic = diagnostic
        };
}
