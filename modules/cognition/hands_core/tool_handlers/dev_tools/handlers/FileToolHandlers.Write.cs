namespace Tools.Handlers;

public partial class FileToolHandlers {
    /// <summary>写入文件到本地文件系统，经过统一写入防御链</summary>
    [McpTool(FileToolNameEnumConstants.FileWrite, "Write a file to the local filesystem", "file")]
    public async Task<ToolResult> FileWriteAsync(
        [McpToolParameter("The absolute path to the file to write (must be absolute, not relative)")] string file_path,
        [McpToolParameter("The content to write to the file")] string content,
        CancellationToken cancellationToken = default) {
        // ── 参数校验 ──
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateStringLength(file_path, 4096, "file_path"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }

        // ── 统一写入防御链 — 每步有名函数，链式编排，任一失败短路 ──
        var (rejection, resolvedPath) = await RunWriteDefenseAsync(
            file_path, content, FileOperationType.Write, "writing", rejectNotebook: false, checkSecrets: true, cancellationToken).ConfigureAwait(false);
        if (rejection is not null) return rejection;
        file_path = resolvedPath;

        // ── 执行写入 ──
        FileWriteResult result;
        try {
            result = await _fileOperationService.WriteFileAsync(
                file_path,
                content,
                cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            RecordFileMetrics(FileOperationType.Write, FileOperationResult.Failed);
            _logger?.LogError(ex, "FileWrite 调用抛出异常: {FilePath}", file_path);
            var exDiagnostic = ToolDiagnostic.Create("WriteFailed",
                $"写入文件失败: {ex.Message}",
                [new DiagnosticDetail("filePath", file_path), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件权限、是否被其他进程锁定、磁盘空间是否充足。"]);
            return ToolResultBuilder.Error().WithText(exDiagnostic.FormattedMessage).WithDiagnostic(exDiagnostic).Build();
        }

        if (!result.Success) {
            RecordFileMetrics(FileOperationType.Write, FileOperationResult.Failed);
            var builder = ToolResultBuilder.Error().WithText(result.ErrorMessage ?? "Failed to write file");
            if (result.Diagnostic is not null)
                builder = builder.WithDiagnostic(result.Diagnostic);
            return builder.Build();
        }

        // ── 构建成功响应 ──
        var response = result.Operation == FileOperationTypeEnumConstants.Create
            ? $"File created successfully at: {result.FilePath}"
            : $"The file {result.FilePath} has been updated successfully.";

        // 附加 structuredPatch 到 ToolResult — 对齐 TS FileWriteTool 返回 structuredPatch
        var toolResult = ToolResultBuilder.Success().WithText(response).Build();
        if (result.StructuredPatch.Any()) {
            toolResult.StructuredPatch = result.StructuredPatch.ToArray();
        }

        // ── 统一写入后通知 — LSP 诊断清除 + LSP 文件变更 + 遥测 + 写入监听器 ──
        _writeDefense.NotifyWriteComplete(result.FilePath, content, FileToolNameEnumConstants.FileWrite, FileOperationType.Write);
        return toolResult;
    }

    private async Task<(ToolResult? Rejection, string ResolvedPath)> RunWriteDefenseAsync(
        string filePath, string? content, FileOperationType operation, string verb,
        bool rejectNotebook, bool checkSecrets, CancellationToken cancellationToken) {
        var chain = _writeDefense
            .Begin(filePath, content, operation, verb)
            .Then(_writeDefense.RejectUncPath);
        if (rejectNotebook)
            chain = chain.Then(_writeDefense.RejectNotebookEdit);
        chain = chain.Then(_writeDefense.ResolveSandboxAsync);
        if (checkSecrets)
            chain = chain.Then(_writeDefense.CheckTeamMemSecrets);
        chain = chain
            .Then(_writeDefense.RequireReadBeforeWrite)
            .Then(_writeDefense.GuardStaleWriteAsync)
            .Then(_writeDefense.BackupBeforeWriteAsync);
        var safety = await chain.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return (safety.Rejection, safety.Context.ResolvedPath);
    }
}