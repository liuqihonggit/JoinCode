
namespace IO;

/// <summary>
/// File edit service - provides file editing capabilities
/// </summary>
public sealed class FileEditor {
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;
    private readonly FileOperationConfig _config;

    /// <summary>
    /// 构造文件编辑器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="config">文件操作配置</param>
    /// <param name="logger">可选日志记录器</param>
    public FileEditor(IFileSystem fs, FileOperationConfig config, ILogger? logger = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger;
    }

    /// <summary>
    /// Edit file content (search and replace)
    /// </summary>
    public async Task<FileEditResult> EditFileAsync(
        string filePath,
        string oldString,
        string newString,
        bool replaceAll = false,
        CancellationToken cancellationToken = default) {
        // Empty old_string with non-empty new_string means creating a new file (TS behavior)
        if (string.IsNullOrEmpty(oldString)) {
            return await CreateNewFileViaEditAsync(filePath, oldString, newString, cancellationToken).ConfigureAwait(false);
        }

        if (oldString == newString) {
            return FileEditResult.FailureResult(filePath, oldString, newString, "old_string and new_string must be different");
        }

        var normalizedPath2 = FileSystemPathNormalizer.Normalize(_fs, filePath);
        return await EditExistingFileAsync(normalizedPath2, oldString, newString, replaceAll, cancellationToken).ConfigureAwait(false);
    }

    private async Task<FileEditResult> EditExistingFileAsync(
        string normalizedPath2, string oldString, string newString, bool replaceAll, CancellationToken cancellationToken) {
        try {
            var validationFailure = ValidateEditableFile(normalizedPath2, oldString, newString);
            if (validationFailure is not null) return validationFailure;

            var (originalContent, hasCrlf, fileEncoding) = await ReadFileWithLineEndingDetectionAsync(normalizedPath2, cancellationToken).ConfigureAwait(false);

            var (normalizedOld, normalizedNew, normalizedContent) = FileEditTextOps.NormalizeForMatch(oldString, newString, originalContent);

            // Step 1: Try exact match, then findActualString (quote normalization), then desanitize
            var (actualOldString, matchedOld, matchedNew) = ResolveActualOldString(normalizedContent, normalizedOld, normalizedNew);
            normalizedOld = matchedOld;
            normalizedNew = matchedNew;

            if (actualOldString is null) {
                var diagnostic = EditDiagnosticBuilder.BuildDiagnostic(normalizedContent, normalizedOld);
                return FileEditResult.FailureResult(normalizedPath2, oldString, newString,
                    diagnostic.ToToolDiagnostic());
            }

            // Step 2: Preserve quote style - if file uses curly quotes, apply them to new_string
            var actualNewString = FileEditTextOps.PreserveQuoteStyle(normalizedOld, actualOldString, normalizedNew);

            // Step 3: Strip trailing whitespace from new_string (except for .md/.mdx files)
            if (!FileEditTextOps.IsMarkdownFile(normalizedPath2)) {
                actualNewString = FileEditTextOps.StripTrailingWhitespace(actualNewString);
            }

            var uniquenessError = FileEditTextOps.CheckUniqueOccurrence(normalizedContent, normalizedOld, replaceAll);
            if (uniquenessError is not null) {
                return FileEditResult.FailureResult(normalizedPath2, oldString, newString, uniquenessError);
            }

            var (updatedContent, replaceCount) = FileEditTextOps.ApplyReplacement(normalizedContent, actualOldString, actualNewString, replaceAll);

            updatedContent = FileEditTextOps.RestoreLineEndings(updatedContent, hasCrlf);

            await WriteFileWithLockAsync(normalizedPath2, updatedContent, cancellationToken, fileEncoding).ConfigureAwait(false);

            _logger?.LogInformation(
                "File edited: {FilePath} (replaced {Count} occurrence(s))",
                normalizedPath2,
                replaceCount);

            return BuildEditSuccessResult(normalizedPath2, oldString, newString, originalContent, updatedContent, replaceCount, cancellationToken);
        } catch (Exception ex) {
            _logger?.LogError(ex, "Edit file failed: {FilePath}", normalizedPath2);
            return BuildEditExceptionResult(normalizedPath2, oldString, newString, ex);
        }
    }

    private FileEditResult? ValidateEditableFile(string normalizedPath, string oldString, string newString) {
        if (!_fs.FileExists(normalizedPath)) {
            return FileEditResult.FailureResult(normalizedPath, oldString, newString,
                FileSuggestionHelper.BuildFileNotFoundDiagnostic(normalizedPath, _fs));
        }

        var fileLength = _fs.GetFileLength(normalizedPath);
        const long maxEditFileSize = 1024L * 1024 * 1024;
        if (fileLength > maxEditFileSize) {
            return FileEditResult.FailureResult(normalizedPath, oldString, newString,
                $"File too large ({fileLength} bytes) to edit. Maximum editable file size is 1 GB");
        }
        return null;
    }

    private static (string? ActualOldString, string NormalizedOld, string NormalizedNew) ResolveActualOldString(
        string normalizedContent, string normalizedOld, string normalizedNew) {
        var actualOldString = FileEditTextOps.FindActualString(normalizedContent, normalizedOld);
        if (actualOldString is null) {
            // Try desanitizing the old_string (reverse API sanitization of XML tags)
            var (actual, old, newStr) = TryDesanitizeMatch(normalizedContent, normalizedOld, normalizedNew);
            return (actual, old, newStr);
        }
        return (actualOldString, normalizedOld, normalizedNew);
    }

    private static FileEditResult BuildEditSuccessResult(
        string normalizedPath, string oldString, string newString, string originalContent,
        string updatedContent, int replaceCount, CancellationToken cancellationToken) =>
        FileEditResult.SuccessResult(
            normalizedPath,
            oldString,
            newString,
            originalContent,
            updatedContent,
            replaceCount,
            StructuredPatchGenerator.Generate(normalizedPath, originalContent, updatedContent, cancellationToken: cancellationToken));

    private static FileEditResult BuildEditExceptionResult(string normalizedPath, string oldString, string newString, Exception ex) {
        var diagnostic = ToolDiagnostic.Create("EditFailed",
            $"编辑文件失败: {ex.Message}",
            [new DiagnosticDetail("filePath", normalizedPath), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
            ["检查文件权限、是否被其他进程锁定。"]);
        return FileEditResult.FailureResult(normalizedPath, oldString, newString, diagnostic);
    }

    /// <summary>
    /// 通过 edit 创建新文件（old_string 为空时的分支，提取以扁平化嵌套）
    /// </summary>
    private async Task<FileEditResult> CreateNewFileViaEditAsync(
        string filePath, string oldString, string newString, CancellationToken cancellationToken) {
        if (string.IsNullOrEmpty(newString)) {
            return FileEditResult.FailureResult(filePath, oldString, newString, "old_string and new_string are both empty");
        }

        var normalizedPath = FileSystemPathNormalizer.Normalize(_fs, filePath);
        try {
            if (_fs.FileExists(normalizedPath)) {
                var (existingContent, _) = await ReadFileWithEncodingAsync(normalizedPath, cancellationToken).ConfigureAwait(false);
                if (existingContent.Trim() != string.Empty)
                    return FileEditResult.FailureResult(normalizedPath, oldString, newString,
                        "Cannot create new file - file already exists and is not empty");
                // Empty file with empty old_string is valid - replacing empty with content
            }

            // Ensure parent directory exists
            var dir = Path.GetDirectoryName(normalizedPath);
            if (!string.IsNullOrEmpty(dir) && !_fs.DirectoryExists(dir)) {
                _fs.CreateDirectory(dir);
            }

            var normalizedNew = newString.Replace("\r\n", "\n");
            await WriteFileWithLockAsync(normalizedPath, normalizedNew, cancellationToken).ConfigureAwait(false);

            _logger?.LogInformation("File created via edit: {FilePath}", normalizedPath);

            return FileEditResult.SuccessResult(normalizedPath, oldString, newString, string.Empty, normalizedNew, 1,
                StructuredPatchGenerator.Generate(normalizedPath, string.Empty, normalizedNew, cancellationToken: cancellationToken));
        } catch (Exception ex) {
            _logger?.LogError(ex, "Create file via edit failed: {FilePath}", normalizedPath);
            var diagnostic = ToolDiagnostic.Create("EditFailed",
                $"创建文件失败: {ex.Message}",
                [new DiagnosticDetail("filePath", normalizedPath), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件路径是否有效、目录是否存在、是否有写入权限。"]);
            return FileEditResult.FailureResult(normalizedPath, oldString, newString, diagnostic);
        }
    }

    /// <summary>
    /// 尝试反规范化匹配 old_string（提取以扁平化嵌套）
    /// </summary>
    /// <returns>(匹配到的实际字符串, 更新后的 normalizedOld, 更新后的 normalizedNew)</returns>
    private static (string? ActualOldString, string NormalizedOld, string NormalizedNew) TryDesanitizeMatch(
        string normalizedContent, string normalizedOld, string normalizedNew) {
        var (desanitizedOld, appliedReplacements) = FileEditTextOps.DesanitizeMatchString(normalizedOld);
        if (desanitizedOld == normalizedOld)
            return (null, normalizedOld, normalizedNew);

        var actualOldString = FileEditTextOps.FindActualString(normalizedContent, desanitizedOld);
        if (actualOldString is null)
            return (null, normalizedOld, normalizedNew);

        foreach (var (from, to) in appliedReplacements) {
            normalizedNew = normalizedNew.Replace(from, to);
        }
        return (actualOldString, desanitizedOld, normalizedNew);
    }

    /// <summary>
    /// Edit file content by line range
    /// </summary>
    public async Task<FileLineEditResult> EditByLineRangeAsync(
        LineRangeEditRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);

        var (filePath, startLine, endLine, newContent) = (request.FilePath, request.StartLine, request.EndLine, request.NewContent);

        var rangeError = FileEditTextOps.ValidateLineRange(startLine, endLine);
        if (rangeError is not null) {
            return FileLineEditResult.FailureResult(filePath, startLine, endLine, rangeError);
        }

        var normalizedPath = FileSystemPathNormalizer.Normalize(_fs, filePath);

        try {
            if (!_fs.FileExists(normalizedPath)) {
                return FileLineEditResult.FailureResult(normalizedPath, startLine, endLine,
                    FileSuggestionHelper.BuildFileNotFoundDiagnostic(normalizedPath, _fs));
            }

            // 对齐 TS: 检测 BOM 编码
            var fileEncoding = await FileEncodingDetector.DetectFromFileAsync(normalizedPath, _fs, cancellationToken).ConfigureAwait(false);

            // Read all lines — UTF-8 用 mmap + LineSpanIndexer，其他编码走 StreamReader
            var allLines = await ReadAllLinesForEditAsync(normalizedPath, fileEncoding, cancellationToken).ConfigureAwait(false);
            var totalLines = allLines.Count;

            if (startLine > totalLines) {
                return FileLineEditResult.FailureResult(normalizedPath, startLine, endLine, $"Start line ({startLine}) exceeds total line count ({totalLines})");
            }

            var (actualEndLine, replacedLinesCount) = FileEditTextOps.ComputeActualEndLine(startLine, endLine, totalLines);
            var originalContent = FileEditTextOps.ExtractOriginalContent(allLines, startLine, replacedLinesCount);
            var updatedFileContent = FileEditTextOps.BuildUpdatedFileContent(allLines, startLine, actualEndLine, totalLines, newContent);

            // Write file — 保持原始编码
            await WriteFileWithLockAsync(normalizedPath, updatedFileContent, cancellationToken, fileEncoding).ConfigureAwait(false);

            _logger?.LogInformation(
                "File line range edited: {FilePath} (lines {StartLine}-{EndLine}, replaced {Count} lines)",
                normalizedPath,
                startLine,
                actualEndLine,
                replacedLinesCount);

            return FileLineEditResult.SuccessResult(
                normalizedPath,
                startLine,
                actualEndLine,
                originalContent,
                newContent,
                updatedFileContent,
                replacedLinesCount);
        } catch (Exception ex) {
            _logger?.LogError(ex, "Edit file by line range failed: {FilePath}", normalizedPath);
            var diagnostic = ToolDiagnostic.Create("LineEditFailed",
                $"按行范围编辑失败: {ex.Message}",
                [new DiagnosticDetail("filePath", normalizedPath), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件权限、是否被其他进程锁定。"]);
            return FileLineEditResult.FailureResult(normalizedPath, startLine, endLine, diagnostic);
        }
    }



    private async Task<List<string>> ReadAllLinesForEditAsync(string normalizedPath, Encoding fileEncoding, CancellationToken cancellationToken) {
        // Read all lines — UTF-8 用 mmap + LineSpanIndexer，其他编码走 StreamReader
        if (fileEncoding is UTF8Encoding) {
            var content = await _fs.ReadAllTextAsync(normalizedPath, cancellationToken).ConfigureAwait(false);
            var contentSpan = content.AsSpan();
            var ranges = LineSpanIndexer.BuildLineRanges(contentSpan, cancellationToken);
            var lines = new List<string>(ranges.Count);
            foreach (var (start, length) in ranges)
                lines.Add(new string(contentSpan.Slice(start, length)));
            return lines;
        }

        var streamLines = new List<string>();
        await using var stream = _fs.CreateStream(normalizedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, fileEncoding);
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null)
            streamLines.Add(line);
        return streamLines;
    }

    private async Task<(string Content, bool HasCrlf, Encoding Encoding)> ReadFileWithLineEndingDetectionAsync(string path, CancellationToken ct) {
        var snapshot = await AtomicFile.ReadSnapshotAsync(_fs, path, ct).ConfigureAwait(false);
        return (snapshot.Text, snapshot.HasCrlf, snapshot.Encoding);
    }

    private async Task<(string Content, Encoding Encoding)> ReadFileWithEncodingAsync(string path, CancellationToken ct) {
        var snapshot = await AtomicFile.ReadSnapshotAsync(_fs, path, ct).ConfigureAwait(false);
        return (snapshot.Text, snapshot.Encoding);
    }

    private Task WriteFileWithLockAsync(string path, string content, CancellationToken ct, Encoding? encoding = null) {
        return AtomicFile.WriteAsync(_fs, path, content, encoding ?? Encoding.UTF8, ct);
    }

    // 兼容委派：test/unit/infra.tests 直接调用这些纯工具方法；实现已迁至 FileEditTextOps。
    internal static (string NormalizedOld, string NormalizedNew, string NormalizedContent) NormalizeForMatch(string a, string b, string c) => FileEditTextOps.NormalizeForMatch(a, b, c);
    internal static bool IsMarkdownFile(string path) => FileEditTextOps.IsMarkdownFile(path);
    internal static string? CheckUniqueOccurrence(string content, string oldString, bool replaceAll) => FileEditTextOps.CheckUniqueOccurrence(content, oldString, replaceAll);
    internal static (string UpdatedContent, int ReplaceCount) ApplyReplacement(string content, string oldString, string newString, bool replaceAll) => FileEditTextOps.ApplyReplacement(content, oldString, newString, replaceAll);
    internal static string RestoreLineEndings(string content, bool hasCrlf) => FileEditTextOps.RestoreLineEndings(content, hasCrlf);
    internal static int CountOccurrences(string text, string substring) => FileEditTextOps.CountOccurrences(text, substring);
    internal static string? ValidateLineRange(int startLine, int endLine) => FileEditTextOps.ValidateLineRange(startLine, endLine);
    internal static (int ActualEndLine, int ReplacedLinesCount) ComputeActualEndLine(int startLine, int endLine, int totalLines) => FileEditTextOps.ComputeActualEndLine(startLine, endLine, totalLines);
    internal static string ExtractOriginalContent(List<string> allLines, int startLine, int replacedLinesCount) => FileEditTextOps.ExtractOriginalContent(allLines, startLine, replacedLinesCount);
    internal static string BuildUpdatedFileContent(List<string> allLines, int startLine, int actualEndLine, int totalLines, string newContent) => FileEditTextOps.BuildUpdatedFileContent(allLines, startLine, actualEndLine, totalLines, newContent);
    internal static string StripLineNumberPrefixes(string text) => FileEditTextOps.StripLineNumberPrefixes(text);
}