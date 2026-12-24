namespace Tools.Handlers;

public partial class FileToolHandlers {
    /// <summary>从本地文件系统读取文件，支持文本/图像/PDF/Notebook 等格式</summary>

    [McpTool(FileToolNameEnumConstants.FileRead, "Read a file from the local filesystem", "file", ConcurrencySafe = true)]
    public async Task<ToolResult> FileReadAsync(
        [McpToolParameter("The absolute path to the file to read")] string file_path,
        [McpToolParameter("The line number to start reading from (1-based). Only use for large files.", Required = false)] int? offset = null,
        [McpToolParameter("The number of lines to read. Only use for large files.", Required = false)] int? limit = null,
        [McpToolParameter("Page range for PDF files (e.g., \"1-5\", \"3\", \"10-20\"). Only applicable to PDF files. Maximum 20 pages per request.", Required = false)] string? pages = null,
        CancellationToken cancellationToken = default) {
        if (ValidateFileReadArguments(file_path, offset, limit) is { } validationFailure) {
            return validationFailure;
        }
        if (ValidateReadPath(file_path) is { } pathFailure) {
            return pathFailure;
        }

        var ext = Path.GetExtension(file_path).ToLowerInvariant();
        var extWithoutDot = ext.Length > 0 ? ext[1..] : string.Empty;
        // 图像文件特殊处理（不作为二进制拒绝，而是读取为图像）
        if (FileSpecialFormatReader.IsImageExtension(extWithoutDot)) {
            return await _specialReader.ReadImageFileAsync(file_path, extWithoutDot, cancellationToken).ConfigureAwait(false);
        }
        // 对齐 TS: FileReadTool — PDF 文件特殊处理（读取为 base64）
        if (PdfReader.IsPdfExtension(file_path)) {
            return await _specialReader.ReadPdfFileAsync(file_path, pages, cancellationToken).ConfigureAwait(false);
        }
        // 对齐 TS: FileReadTool — Notebook 文件特殊处理（格式化输出）
        if (NotebookReader.IsNotebookExtension(file_path)) {
            return await _specialReader.ReadNotebookFileAsync(file_path, cancellationToken).ConfigureAwait(false);
        }
        if (BinaryFileDetector.IsBinaryExtension(ext)) {
            return BuildBinaryExtensionFailure(file_path, ext);
        }

        file_path = await ResolveSandboxPathAsync(file_path, cancellationToken).ConfigureAwait(false);
        if (TryBuildUnchangedFileResult(file_path, offset, limit) is { } unchangedResult) {
            return unchangedResult;
        }

        var fileOffset = offset.HasValue ? offset.Value - 1 : (int?)null;
        var readOutcome = await ReadFileWithFailureResultAsync(file_path, fileOffset, limit, cancellationToken).ConfigureAwait(false);
        if (readOutcome.Error is { } readError) {
            return readError;
        }
        if (readOutcome.Result is null) {
            return ToolResultBuilder.Error().WithText("Failed to read file").Build();
        }
        var result = readOutcome.Result;
        if (!result.Success) {
            return BuildReadFailureResult(result);
        }
        if (TryBuildEmptyOrShortFileResult(result, offset) is { } emptyResult) {
            return emptyResult;
        }
        if (ValidateReadTokenLimit(file_path, result.Content) is { } tokenFailure) {
            return tokenFailure;
        }

        var compactPrefix = _ctx.Edit.FileOperationConfig?.CompactLinePrefix ?? true;
        var responseText = await BuildReadResponseTextAsync(file_path, result, compactPrefix, cancellationToken).ConfigureAwait(false);
        return FinalizeReadSuccess(file_path, result, offset, limit, responseText);
    }

    private static ToolResult? ValidateFileReadArguments(string filePath, int? offset, int? limit) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(filePath, "file_path"),
            ValidationHelper.ValidateStringLength(filePath, 4096, "file_path"),
            ValidationHelper.ValidateRange(offset, 1, int.MaxValue, "offset"),
            ValidationHelper.ValidateRange(limit, 1, int.MaxValue, "limit"));
        if (validationError == null) {
            return null;
        }
        var validationDiag = BuildValidationErrorDiagnostic(validationError);
        return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
    }

    private static ToolResult? ValidateReadPath(string filePath) {
        if (PathGuardNode.IsUncPath(filePath)) {
            var uncDiagnostic = ToolDiagnostic.Create(
                "UncPathRejected",
                "Cannot read UNC path files (starting with \\\\), this may lead to credential leakage.",
                [new DiagnosticDetail("filePath", filePath)],
                ["使用本地文件路径替代 UNC 路径。"]);
            return ToolResultBuilder.Error().WithText(uncDiagnostic.FormattedMessage).WithDiagnostic(uncDiagnostic).Build();
        }
        if (IsBlockedDevicePath(filePath)) {
            var devDiagnostic = ToolDiagnostic.Create(
                "DevicePathRejected",
                $"Cannot read '{filePath}': this device file would block or produce infinite output.",
                [new DiagnosticDetail("filePath", filePath)],
                ["使用常规文件路径，避免读取设备文件（如 CON、PRN、NUL、COM1-9、LPT1-9）。"]);
            return ToolResultBuilder.Error().WithText(devDiagnostic.FormattedMessage).WithDiagnostic(devDiagnostic).Build();
        }
        return null;
    }

    private static ToolResult BuildBinaryExtensionFailure(string filePath, string ext) {
        var binExtDiagnostic = ToolDiagnostic.Create(
            "BinaryExtensionRejected",
            $"This tool cannot read binary files. The file appears to be a binary {ext} file.",
            [new DiagnosticDetail("filePath", filePath), new DiagnosticDetail("extension", ext)],
            [$"使用适当的工具分析二进制文件（如 {FileToolNameEnumConstants.FileRead} 读取图片、{FileToolNameEnumConstants.FileRead} 读取 PDF）。"]);
        return ToolResultBuilder.Error().WithText(binExtDiagnostic.FormattedMessage).WithDiagnostic(binExtDiagnostic).Build();
    }

    private ToolResult? TryBuildUnchangedFileResult(string filePath, int? offset, int? limit) {
        // 对齐 TS: readFileState dedup — 检查文件是否已读取且未修改
        var existingState = _ctx.Observability.FileStateCache?.GetReadState(filePath);
        if (existingState is null || existingState.IsPartialView || !existingState.Offset.HasValue
            || existingState.Offset != (offset.HasValue ? offset.Value - 1 : (int?)null)
            || existingState.Limit != limit) {
            return null;
        }
        try {
            var currentMtimeMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(filePath)).ToUnixTimeMilliseconds();
            if (currentMtimeMs != existingState.TimestampMs) {
                return null;
            }
            RecordFileMetrics(FileOperationType.Read, FileOperationResult.Ok);
            return ToolResultBuilder.Success()
                .WithText("File unchanged since last read. The content from the earlier Read tool_result in this conversation is still current — refer to that instead of re-reading.")
                .Build();
        } catch (Exception ex) {
            // stat 失败（文件可能被删除），降级为完整读取
            _logger?.LogWarning(ex, "文件 stat 检查失败，降级为完整读取");
            return null;
        }
    }

    private async Task<(FileReadResult? Result, ToolResult? Error)> ReadFileWithFailureResultAsync(
        string filePath, int? fileOffset, int? limit, CancellationToken cancellationToken) {
        try {
            var result = await _fileOperationService.ReadFileAsync(
                filePath, fileOffset, limit, cancellationToken).ConfigureAwait(false);
            return (result, null);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.Read, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileRead 调用抛出异常: {FilePath}", filePath);
            var exDiagnostic = ToolDiagnostic.Create(
                "ReadFailed",
                $"读取文件失败: {ex.Message}",
                [new DiagnosticDetail("filePath", filePath), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件权限、是否被其他进程锁定。"]);
            return (null, ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build());
        }
    }

    private static ToolResult BuildReadFailureResult(FileReadResult result) {
        var builder = ToolResultBuilder.Error().WithText(result.ErrorMessage ?? "Failed to read file");
        if (result.Diagnostic is not null)
            builder = builder.WithDiagnostic(result.Diagnostic);
        return builder.Build();
    }

    private ToolResult? TryBuildEmptyOrShortFileResult(FileReadResult result, int? offset) {
        if (result.TotalLines == 0) {
            RecordFileMetrics(FileOperationType.Read, FileOperationResult.Ok);
            return ToolResultBuilder.Success().WithText("<system-reminder>Warning: the file exists but the contents are empty.</system-reminder>").Build();
        }
        if (result.NumLines == 0 && offset.HasValue && offset.Value > result.TotalLines) {
            RecordFileMetrics(FileOperationType.Read, FileOperationResult.Ok);
            return ToolResultBuilder.Success().WithText($"<system-reminder>Warning: the file exists but is shorter than the provided offset ({offset.Value}). The file has {result.TotalLines} lines.</system-reminder>").Build();
        }
        return null;
    }

    private ToolResult? ValidateReadTokenLimit(string filePath, string content) {
        // Token limit check (matches TS: validateContentTokens)
        var maxTokens = _ctx.Edit.FileOperationConfig is { MaxReadTokens: > 0 } fileConfig
            ? fileConfig.MaxReadTokens
            : 25000;
        var estimatedTokens = FileSpecialFormatReader.EstimateTokenCount(content, filePath);
        if (estimatedTokens <= maxTokens) {
            return null;
        }
        RecordFileMetrics(FileOperationType.Read, FileOperationResult.TokenExceeded);
        var tokenDiagnostic = ToolDiagnostic.Create(
            "TokenLimitExceeded",
            $"File content ({estimatedTokens} tokens) exceeds maximum allowed tokens ({maxTokens}).",
            [
                new DiagnosticDetail("filePath", filePath),
                new DiagnosticDetail("estimatedTokens", estimatedTokens.ToString()),
                new DiagnosticDetail("maxTokens", maxTokens.ToString()),
            ],
            ["使用 offset 和 limit 参数读取文件的部分内容。", $"使用 {SearchToolNameEnumConstants.Grep} 工具搜索特定内容而非读取整个文件。"]);
        return ToolResultBuilder.Error().WithText(tokenDiagnostic.FormattedMessage).WithDiagnostic(tokenDiagnostic).Build();
    }

    private async Task<string> BuildReadResponseTextAsync(string filePath, FileReadResult result, bool compactPrefix, CancellationToken ct) {
        var numberedContent = AddLineNumbers(result.Content, result.StartLine, compactPrefix);
        var response = new StringBuilder(256);
        response.Append("<file_content");
        response.Append(" path=\"").Append(XmlTag.EscapeAttribute(filePath)).Append('"');
        response.Append(" start_line=\"").Append(result.StartLine).Append('"');
        response.Append(" lines=\"").Append(result.NumLines).Append('"');
        response.Append(" total_lines=\"").Append(result.TotalLines).Append("\">");
        response.AppendLine();
        response.Append(numberedContent);
        if (numberedContent.Length > 0 && !numberedContent.EndsWith('\n')) {
            response.AppendLine();
        }
        response.AppendLine("</file_content>");
        // ADR 0251 — 记忆文件时效提示（JSON 账本 recorded_at 优先，缺失回退 mtime）
        if (JccFeatureFlags.MemoryFreshnessEnabled && MemoryFreshnessNote.IsMemoryFile(filePath)) {
            var mtimeMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(filePath)).ToUnixTimeMilliseconds();
            DateTimeOffset? recordedAt = null;
            if (JccFeatureFlags.MemoryFreshnessJsonLedgerEnabled) {
                var cwd = _fs.GetCurrentDirectory();
                var ledger = await MemoryTimestampLedger.ReadAsync(_fs, cwd, ct).ConfigureAwait(false);
                recordedAt = MemoryTimestampLedger.FindRecordedAt(ledger, cwd, filePath);
            }
            var freshnessNote = MemoryFreshnessNote.FreshnessNote(mtimeMs, recordedAt);
            if (!string.IsNullOrEmpty(freshnessNote)) {
                response.Append(freshnessNote);
            }
        }
        response.Append(MalwareReminder);
        return response.ToString();
    }

    private ToolResult FinalizeReadSuccess(string filePath, FileReadResult result, int? offset, int? limit, string responseText) {
        // Record read state for write-before-read validation (timestamp 使用文件 mtime 而非当前时间)
        long recordTimestampMs;
        try {
            recordTimestampMs = new DateTimeOffset(_fs.GetLastWriteTimeUtc(result.FilePath)).ToUnixTimeMilliseconds();
        } catch {
            recordTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        _ctx.Observability.FileStateCache?.RecordRead(
            result.FilePath, result.Content, recordTimestampMs,
            offset.HasValue ? offset.Value - 1 : null, limit);

        // 对齐 TS: FileReadTool — 通知文件读取监听器（仅文本文件读取成功后触发）
        _ctx.Observability.FileReadListenerRegistry?.Notify(new FileReadEventArgs {
            FilePath = result.FilePath,
            Content = result.Content,
        });
        // 对齐 TS: tengu_session_file_read + tengu_file_operation — 详细遥测
        RecordFileReadTelemetry(result.FilePath, result.Content, result.TotalLines, result.NumLines, offset, limit);
        RecordFileMetrics(FileOperationType.Read, FileOperationResult.Ok);
        return ToolResultBuilder.Success().WithText(responseText).Build();
    }
}
