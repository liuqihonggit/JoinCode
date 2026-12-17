namespace Tools.Handlers;

public partial class FileToolHandlers {
    /// <summary>通过搜索替换编辑文件内容，经过统一写入防御链</summary>
    [McpTool(FileToolNameEnumConstants.FileEdit, "Edit file contents by search-and-replace", "file")]
    public async Task<ToolResult> FileEditAsync(
        [McpToolParameter("File path, relative or absolute")] string file_path,
        [McpToolParameter("String to replace (must match exactly)")] string old_string,
        [McpToolParameter("Replacement string")] string new_string,
        [McpToolParameter("Replace all occurrences, default false", Required = false, DefaultValue = "false")] bool replace_all = false,
        CancellationToken cancellationToken = default) {
        // ── 参数校验 ──
        var validationError = ValidateEditFilePath(file_path);
        if (validationError != null) {
            return validationError;
        }

        // ── 统一写入防御链 — FileEdit 独有校验全部进链按需调用 ──
        var safety = await _writeDefense
            .Begin(file_path, new_string, FileOperationType.Edit, "editing", old_string, new_string, replace_all)
            .Then(_writeDefense.RejectUncPath)              // UNC 路径拒绝（防凭据泄露）
            .Then(_writeDefense.RejectNotebookEdit)         // .ipynb 拒绝（引导用 NotebookEdit）
            .Then(_writeDefense.RejectIdenticalStrings)     // old==new 无变化拒绝
            .Then(_writeDefense.ResolveSandboxAsync)        // 沙箱路径解析
            .Then(_writeDefense.CheckTeamMemSecrets)        // 团队密钥检测
            .Then(_writeDefense.ValidateSettingsEditAsync)  // settings 文件合法性校验
            .Then(_writeDefense.ValidateKeywordSectionsEdit)// keyword-sections.json 权限校验
            .Then(_writeDefense.ValidateDoctorAgentEdit)    // doctor Agent 路径范围校验
            .Then(_writeDefense.RequireReadBeforeWrite)     // 写前读校验
            .Then(_writeDefense.GuardStaleWriteAsync)       // 脏写保护
            .Then(_writeDefense.BackupBeforeWriteAsync)     // 写前备份
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);

        if (safety.Rejection is not null) return safety.Rejection;
        file_path = safety.Context.ResolvedPath;

        // ── 执行编辑 ──
        FileEditResult result;
        try {
            result = await _fileOperationService.EditFileAsync(
                file_path,
                old_string,
                new_string,
                replace_all,
                cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.Edit, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileEdit 调用抛出异常: {FilePath}", file_path);
            return BuildEditExceptionResult(ex, file_path);
        }

        if (!result.Success) {
            RecordFileMetrics(FileOperationType.Edit, FileOperationResult.Failed);
            return BuildEditFailureResult(result);
        }

        // ── 构建成功响应 ──
        var toolResult = BuildEditSuccessResult(result, replace_all);

        // ── 统一写入后通知 — LSP 诊断清除 + LSP 文件变更 + 遥测 + 写入监听器 ──
        _writeDefense.NotifyWriteComplete(result.FilePath, null, FileToolNameEnumConstants.FileEdit, FileOperationType.Edit);
        return toolResult;
    }

    private static ToolResult BuildEditExceptionResult(Exception ex, string filePath) {
        var exDiagnostic = ToolDiagnostic.Create("EditFailed",
            $"编辑文件失败: {ex.Message}",
            [new DiagnosticDetail("filePath", filePath), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
            ["检查文件权限、是否被其他进程锁定。"]);
        return ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build();
    }

    private static ToolResult BuildEditFailureResult(FileEditResult result) {
        var builder = ToolResultBuilder.Error().WithText(result.ErrorMessage ?? "Failed to edit file");
        if (result.Diagnostic is not null)
            builder = builder.WithDiagnostic(result.Diagnostic);
        return builder.Build();
    }

    private static ToolResult? ValidateEditFilePath(string filePath) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(filePath, "file_path"),
            ValidationHelper.ValidateStringLength(filePath, 4096, "file_path"));
        if (validationError is null) {
            return null;
        }
        var validationDiag = BuildValidationErrorDiagnostic(validationError);
        return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
    }

    private static ToolResult BuildEditSuccessResult(FileEditResult result, bool replaceAll) {
        var fileSize = ContentReplacementConstants.FormatFileSize(result.UpdatedContent.Length);
        var lineCount = result.UpdatedContent.AsSpan().Count('\n') + 1;
        var response = replaceAll
            ? $"The file {result.FilePath} has been updated. All {result.ReplaceCount} occurrences were successfully replaced. ({fileSize}, {lineCount} lines)"
            : $"The file {result.FilePath} has been updated successfully. ({fileSize}, {lineCount} lines)";

        // 附加 structuredPatch 到 ToolResult — 对齐 TS FileEditTool 返回 structuredPatch
        var toolResult = ToolResultBuilder.Success().WithText(response).Build();
        if (result.StructuredPatch.Any()) {
            toolResult.StructuredPatch = result.StructuredPatch.ToArray();
        }
        return toolResult;
    }

    /// <summary>使用正则模式编辑文件，替换匹配的文本</summary>
    [McpTool(FileToolNameEnumConstants.FileEditRegex, "Edit file using regex pattern to replace matched text", "file")]
    public async Task<ToolResult> FileEditRegexAsync(
        [McpToolParameter("File path, relative or absolute")] string file_path,
        [McpToolParameter("Regex pattern")] string pattern,
        [McpToolParameter("Replacement string")] string replacement,
        [McpToolParameter("Replace all matches, default true", Required = false, DefaultValue = "true")] bool replace_all = true,
        CancellationToken cancellationToken = default) {
        if (_ctx.Edit.FileEditLogic == null) {
            var notInitDiag = BuildFileEditServiceNotInitializedDiagnostic();
            return ToolResultBuilder.Error().WithText(notInitDiag.FormattedMessage).WithDiagnostic(notInitDiag).Build();
        }

        // ── 参数校验 ──
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateRequired(pattern, "pattern"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }

        // ── 统一写入防御链 — replacement 可能含密钥，必须检测 ──
        var (regexRejection, regexResolvedPath) = await RunWriteDefenseAsync(
            file_path, replacement, FileOperationType.EditRegex, "editing", rejectNotebook: true, checkSecrets: true, cancellationToken).ConfigureAwait(false);
        if (regexRejection is not null) return regexRejection;
        file_path = regexResolvedPath;

        // ── 执行正则编辑 ──
        FileEditResult result;
        try {
            result = await _ctx.Edit.FileEditLogic.EditWithRegexAsync(file_path, pattern, replacement, replace_all, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.EditRegex, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileEditRegex 调用抛出异常: {FilePath}", file_path);
            var exDiagnostic = ToolDiagnostic.Create("EditRegexFailed",
                $"正则编辑失败: {ex.Message}",
                [new DiagnosticDetail("filePath", file_path), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查正则表达式语法、文件权限。"]);
            return ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build();
        }

        if (!result.Success) {
            RecordFileMetrics(FileOperationType.EditRegex, FileOperationResult.Failed);
            var builder = ToolResultBuilder.Error().WithText(result.ErrorMessage ?? "Regex edit failed");
            if (result.Diagnostic is not null)
                builder = builder.WithDiagnostic(result.Diagnostic);
            return builder.Build();
        }

        // ── 构建成功响应 ──
        var response = new StringBuilder(128);
        response.AppendLine($"File edited: {result.FilePath}");
        response.AppendLine($"Replaced {result.ReplaceCount} occurrence(s)");
        var regexFileSize = ContentReplacementConstants.FormatFileSize(result.UpdatedContent.Length);
        var regexLineCount = result.UpdatedContent.AsSpan().Count('\n') + 1;
        response.AppendLine($"({regexFileSize}, {regexLineCount} lines)");

        // ── 统一写入后通知 ──
        _writeDefense.NotifyWriteComplete(result.FilePath, null, "edit-regex", FileOperationType.EditRegex);
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>在文件指定行后插入新内容</summary>
    [McpTool(FileToolNameEnumConstants.FileInsertLines, "Insert new content after a specified line in the file", "file")]
    public async Task<ToolResult> FileInsertLinesAfterAsync(
        [McpToolParameter("File path, relative or absolute")] string file_path,
        [McpToolParameter("Line number after which to insert (0 for file beginning)")] int after_line,
        [McpToolParameter("New content to insert")] string new_content,
        CancellationToken cancellationToken = default) {
        if (_ctx.Edit.FileEditLogic == null) {
            var notInitDiag = BuildFileEditServiceNotInitializedDiagnostic();
            return ToolResultBuilder.Error().WithText(notInitDiag.FormattedMessage).WithDiagnostic(notInitDiag).Build();
        }

        // ── 参数校验 ──
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateRequired(new_content, "new_content"),
            ValidationHelper.ValidateRange(after_line, 0, int.MaxValue, "after_line"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }

        // ── 统一写入防御链 — new_content 可能含密钥，必须检测 ──
        var (insertRejection, insertResolvedPath) = await RunWriteDefenseAsync(
            file_path, new_content, FileOperationType.InsertLines, "inserting", rejectNotebook: true, checkSecrets: true, cancellationToken).ConfigureAwait(false);
        if (insertRejection is not null) return insertRejection;
        file_path = insertResolvedPath;

        // ── 执行插入行 ──
        FileLineEditResult result;
        try {
            result = await _ctx.Edit.FileEditLogic.InsertLinesAfterAsync(file_path, after_line, new_content, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.InsertLines, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileInsertLines 调用抛出异常: {FilePath}", file_path);
            var exDiagnostic = ToolDiagnostic.Create("InsertLinesFailed",
                $"插入行失败: {ex.Message}",
                [new DiagnosticDetail("filePath", file_path), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件权限、是否被其他进程锁定。"]);
            return ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build();
        }

        if (!result.Success) {
            RecordFileMetrics(FileOperationType.InsertLines, FileOperationResult.Failed);
            var builder = ToolResultBuilder.Error().WithText(result.ErrorMessage ?? "Failed to insert lines");
            if (result.Diagnostic is not null)
                builder = builder.WithDiagnostic(result.Diagnostic);
            return builder.Build();
        }

        // ── 构建成功响应 ──
        var response = new StringBuilder(128);
        response.AppendLine($"Content inserted: {result.FilePath}");
        response.AppendLine($"Inserted {result.ReplacedLinesCount} line(s) after line {after_line}");
        var insFileSize = ContentReplacementConstants.FormatFileSize(result.UpdatedFileContent.Length);
        var insLineCount = result.UpdatedFileContent.AsSpan().Count('\n') + 1;
        response.AppendLine($"({insFileSize}, {insLineCount} lines)");

        // ── 统一写入后通知 ──
        _writeDefense.NotifyWriteComplete(result.FilePath, null, "insert-lines", FileOperationType.InsertLines);
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>删除文件中指定行范围</summary>
    [McpTool(FileToolNameEnumConstants.FileDeleteLines, "Delete a range of lines from the file", "file")]
    public async Task<ToolResult> FileDeleteLinesAsync(
        [McpToolParameter("File path, relative or absolute")] string file_path,
        [McpToolParameter("Start line number (1-based)")] int start_line,
        [McpToolParameter("End line number (1-based)")] int end_line,
        CancellationToken cancellationToken = default) {
        if (_ctx.Edit.FileEditLogic == null) {
            var notInitDiag = BuildFileEditServiceNotInitializedDiagnostic();
            return ToolResultBuilder.Error().WithText(notInitDiag.FormattedMessage).WithDiagnostic(notInitDiag).Build();
        }

        // ── 参数校验 ──
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateRange(start_line, 1, int.MaxValue, "start_line"),
            ValidationHelper.ValidateRange(end_line, 1, int.MaxValue, "end_line"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }

        // ── 统一写入防御链 — 删除行不引入新内容，跳过密钥检测（ContentToCheck=null） ──
        var (deleteRejection, deleteResolvedPath) = await RunWriteDefenseAsync(
            file_path, null, FileOperationType.DeleteLines, "deleting lines", rejectNotebook: true, checkSecrets: false, cancellationToken).ConfigureAwait(false);
        if (deleteRejection is not null) return deleteRejection;
        file_path = deleteResolvedPath;

        // ── 执行删除行 ──
        FileLineEditResult result;
        try {
            result = await _ctx.Edit.FileEditLogic.DeleteLinesAsync(file_path, start_line, end_line, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.DeleteLines, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileDeleteLines 调用抛出异常: {FilePath}", file_path);
            var exDiagnostic = ToolDiagnostic.Create("DeleteLinesFailed",
                $"删除行失败: {ex.Message}",
                [new DiagnosticDetail("filePath", file_path), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件权限、是否被其他进程锁定。"]);
            return ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build();
        }

        if (!result.Success) {
            RecordFileMetrics(FileOperationType.DeleteLines, FileOperationResult.Failed);
            var builder = ToolResultBuilder.Error().WithText(result.ErrorMessage ?? "Failed to delete lines");
            if (result.Diagnostic is not null)
                builder = builder.WithDiagnostic(result.Diagnostic);
            return builder.Build();
        }

        // ── 构建成功响应 ──
        var response = new StringBuilder(128);
        response.AppendLine($"Lines deleted: {result.FilePath}");
        response.AppendLine($"Deleted {result.ReplacedLinesCount} line(s) ({result.StartLine}-{result.EndLine})");
        var delFileSize = ContentReplacementConstants.FormatFileSize(result.UpdatedFileContent.Length);
        var delLineCount = result.UpdatedFileContent.AsSpan().Count('\n') + 1;
        response.AppendLine($"({delFileSize}, {delLineCount} lines)");

        // ── 统一写入后通知 ──
        _writeDefense.NotifyWriteComplete(result.FilePath, null, "delete-lines", FileOperationType.DeleteLines);
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 批量编辑多个文件 — 对每个文件执行相同的搜索替换操作。
    /// </summary>
    /// <param name="old_string">要替换的字符串（必须精确匹配）。</param>
    /// <param name="new_string">替换后的字符串。</param>
    /// <param name="file_paths">文件路径列表。</param>
    /// <param name="replace_all">是否替换所有匹配，默认 true。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>批量编辑结果。</returns>

    [McpTool(FileToolNameEnumConstants.FileBatchEdit, "Batch edit multiple files with the same search-and-replace", "file")]
    public async Task<ToolResult> FileBatchEditAsync(
        [McpToolParameter("String to replace (must match exactly)")] string old_string,
        [McpToolParameter("Replacement string")] string new_string,
        [McpToolParameter("List of file paths")] string[]? file_paths = null,
        [McpToolParameter("Replace all matches, default true", Required = false, DefaultValue = "true")] bool replace_all = true,
        CancellationToken cancellationToken = default) {
        if (_ctx.Edit.FileEditLogic == null) {
            var notInitDiag = BuildFileEditServiceNotInitializedDiagnostic();
            return ToolResultBuilder.Error().WithText(notInitDiag.FormattedMessage).WithDiagnostic(notInitDiag).Build();
        }
        var validationError = ValidateBatchEditInputs(old_string);
        if (validationError is not null) return validationError;
        if (file_paths is not { Length: > 0 } paths) {
            var noPathsDiag = BuildFilePathRequiredDiagnostic();
            return ToolResultBuilder.Error().WithText(noPathsDiag.FormattedMessage).WithDiagnostic(noPathsDiag).Build();
        }

        // ── 统一写入防御链 — 对每个文件并行跑防御链，任一拒绝则该文件跳过编辑 ──
        var defenses = await Task.WhenAll(paths.Select(async path => {
            var safety = await WriteDefense
                .Begin(path, new_string, FileOperationType.BatchEdit, "batch-editing", old_string, new_string, replace_all)
                .Then(_writeDefense.RejectUncPath).Then(_writeDefense.RejectNotebookEdit)
                .Then(_writeDefense.ResolveSandboxAsync).Then(_writeDefense.CheckTeamMemSecrets)
                .Then(_writeDefense.RequireReadBeforeWrite).Then(_writeDefense.GuardStaleWriteAsync)
                .Then(_writeDefense.BackupBeforeWriteAsync).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            return (OriginalPath: path, Safety: safety);
        })).ConfigureAwait(false);

        var rejectedFiles = defenses.Where(d => d.Safety.Rejection is not null)
            .Select(d => (d.OriginalPath, Rejection: d.Safety.Rejection ?? throw new InvalidOperationException($"文件 {d.OriginalPath} 防御拒绝结果缺失")))
            .ToList();
        var resolvedPaths = defenses.Where(d => d.Safety.Rejection is null).Select(d => d.Safety.Context.ResolvedPath).ToArray();

        var (results, editError) = await ExecuteBatchEditsAsync(resolvedPaths, old_string, new_string, replace_all, cancellationToken).ConfigureAwait(false);
        if (editError is not null) return editError;

        var response = new StringBuilder(512);
        response.AppendLine($"Batch edit completed: {results.Count + rejectedFiles.Count} file(s)");
        response.AppendLine();
        var rejectedProjection = rejectedFiles.Select(d => (d.OriginalPath, Content: d.Rejection?.Content ?? throw new InvalidOperationException($"文件 {d.OriginalPath} 防御拒绝结果缺失")));
        var (successCount, failureCount) = AppendBatchEditResponse(response, rejectedProjection, results);
        response.AppendLine();
        response.AppendLine($"Succeeded: {successCount}, Failed: {failureCount}");
        RecordFileMetrics(FileOperationType.BatchEdit, failureCount == 0 ? FileOperationResult.Ok : FileOperationResult.Partial);
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    private ToolResult? ValidateBatchEditInputs(string oldString) {
        var validationError = ValidationHelper.ValidateRequired(oldString, "old_string");
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }
        return null;
    }

    private async Task<(List<BatchEditResult> Results, ToolResult? Error)> ExecuteBatchEditsAsync(
        string[] resolvedPaths, string oldString, string newString, bool replaceAll, CancellationToken cancellationToken) {
        if (resolvedPaths.Length == 0) return ([], null);
        if (_ctx.Edit.FileEditLogic is not { } logic) throw new InvalidOperationException("FileEditLogic not initialized");
        try {
            var results = await logic.BatchEditAsync(resolvedPaths, oldString, newString, replaceAll, cancellationToken).ConfigureAwait(false);
            return ([.. results], null);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.BatchEdit, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileBatchEdit 调用抛出异常");
            var exDiagnostic = ToolDiagnostic.Create("BatchEditFailed", $"批量编辑失败: {ex.Message}",
                [new DiagnosticDetail("exceptionType", ex.GetType().Name)], ["检查文件权限、是否被其他进程锁定。"]);
            return ([], ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build());
        }
    }

    private (int SuccessCount, int FailureCount) AppendBatchEditResponse(
        StringBuilder response, IEnumerable<(string Path, List<ToolContent> Content)> rejectedFiles, List<BatchEditResult> results) {
        var successCount = 0;
        var failureCount = 0;
        foreach (var (rejectedPath, content) in rejectedFiles) {
            failureCount++;
            response.AppendLine($"  {StatusSymbol.Cross.ToValue()} {rejectedPath}: {content}");
        }
        foreach (var item in results) {
            if (item.Result.Success) {
                successCount++;
                _writeDefense.NotifyWriteComplete(item.FilePath, null, "batch-edit", FileOperationType.BatchEdit);
                var batchSize = ContentReplacementConstants.FormatFileSize(item.Result.UpdatedContent.Length);
                response.AppendLine($"  {StatusSymbol.Tick.ToValue()} {item.FilePath} ({item.Result.ReplaceCount} replacement(s), {batchSize})");
            } else {
                failureCount++;
                response.AppendLine($"  {StatusSymbol.Cross.ToValue()} {item.FilePath}: {item.Result.ErrorMessage}");
            }
        }
        return (successCount, failureCount);
    }
}