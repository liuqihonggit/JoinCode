namespace Tools.Handlers;

public partial class FileToolHandlers {
    /// <summary>删除指定文件，删除前自动备份以支持恢复</summary>
    [McpTool(FileToolNameEnumConstants.FileDelete, "Delete the specified file", "file")]
    public async Task<ToolResult> FileDeleteAsync(
        [McpToolParameter("File path, relative or absolute")] string file_path,
        CancellationToken cancellationToken = default) {
        // ── 参数校验 ──
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateStringLength(file_path, 4096, "file_path"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }

        // ── 统一写入防御链 — 删除是销毁操作：UNC 拒绝 + 沙箱解析 + 删除前备份 ──
        // 不需要密钥检测（删除不引入内容）、写前读、脏写保护
        var safety = await _writeDefense
            .Begin(file_path, null, FileOperationType.Delete, "deleting")
            .Then(_writeDefense.RejectUncPath)           // UNC 路径拒绝
            .Then(_writeDefense.ResolveSandboxAsync)     // 沙箱路径解析
            .Then(_writeDefense.BackupBeforeWriteAsync)  // 删除前备份（支持恢复）
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);

        if (safety.Rejection is not null) return safety.Rejection;
        file_path = safety.Context.ResolvedPath;

        var policyRejection = DeletionPathPolicy.Evaluate(file_path);
        if (policyRejection is not null) {
            return ToolResultBuilder.Error().WithText(policyRejection).Build();
        }

        if (!_fs.FileExists(file_path)) {
            RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
            var diagnostic = FileSuggestionHelper.BuildFileNotFoundDiagnostic(file_path, _fs);
            return ToolResultBuilder.Error().WithText(diagnostic.FormattedMessage).WithDiagnostic(diagnostic).Build();
        }

        var fileLength = _fs.GetFileLength(file_path);
        var warnBytes = FeatureFlagCatalog.GetLong("DeletionWarnBytes");
        if (fileLength >= warnBytes) {
            var hardGateMessage = $"⛔ 删除被硬闸阻断：文件大小 {DeletionFacts.FormatBytes(fileLength)} ≥ 硬阈 {DeletionFacts.FormatBytes(warnBytes)}，必须由用户手动执行。\n目标：{file_path}";
            await WriteDeletionAuditAsync(file_path, recursive: false, reason: "file_delete", BuildFilePlan(file_path, fileLength),
                0, 0, 0, 1, "Blocked:size", cancellationToken, toolName: "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Error().WithText(hardGateMessage).Build();
        }

        // 默认软删除：与 delete_path 共用隔离区；移动失败不回退物理删除。
        if (FeatureFlagCatalog.GetBool("DeletionSoftDelete")) {
            return await SoftDeleteFileAsync(file_path, fileLength, cancellationToken).ConfigureAwait(false);
        }

        var success = await _fileOperationService.DeleteFileAsync(
            file_path,
            cancellationToken).ConfigureAwait(false);

        if (!success) {
            RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
            var deleteMsg = $"Failed to delete file: {file_path}\n[诊断] 文件存在但删除失败，可能被其他进程锁定或无删除权限。";
            return ToolResultBuilder.Error().WithText(deleteMsg)
                .WithDiagnostic(ToolDiagnostic.Create("DeleteFailed", deleteMsg,
                    [new DiagnosticDetail("filePath", file_path)],
                    ["文件可能被其他进程锁定或无删除权限。"])).Build();
        }

        // ── 执行后校验：文件必须真的不存在（ADR 0213）──
        if (_fs.FileExists(file_path)) {
            RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
            const string stillExistsMessage = "删除命令返回成功，但文件仍然存在（执行后校验失败）。";
            return ToolResultBuilder.Error().WithText(stillExistsMessage)
                .WithDiagnostic(ToolDiagnostic.Create("DeleteVerifyFailed", stillExistsMessage,
                    [new DiagnosticDetail("filePath", file_path)],
                    ["检查文件是否被其他进程锁定或路径大小写不一致。"])).Build();
        }

        await WriteDeletionAuditAsync(file_path, recursive: false, reason: "file_delete", BuildFilePlan(file_path, fileLength),
            1, 0, 0, 0, "Success", cancellationToken, toolName: "file_delete").ConfigureAwait(false);

        // ── 统一写入后通知 ──
        _writeDefense.NotifyWriteComplete(file_path, null, "delete", FileOperationType.Delete);
        return ToolResultBuilder.Success().WithText($"File deleted: {file_path}").Build();
    }

    /// <summary>文件软删除 — 移入隔离区并写审计；移动失败不物理删除。</summary>
    private async Task<ToolResult> SoftDeleteFileAsync(string filePath, long fileLength, CancellationToken cancellationToken) {
        var retentionDays = Math.Max(1, FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays"));
        DeletionTrashService.TrashMoveResult move;
        try {
            move = await DeletionTrashService.MoveToTrashAsync(
                _fs, filePath, isDirectory: false, ComputePathFingerprint([filePath]), retentionDays).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            var failure = $"移入隔离区失败：{ex.Message}；未执行物理删除。\n目标：{filePath}";
            await WriteDeletionAuditAsync(filePath, recursive: false, reason: "file_delete",
                BuildFilePlan(filePath, fileLength), 0, 0, 1, 1, "TrashFailed", cancellationToken,
                toolName: "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Error().WithText(failure).Build();
        }

        if (_fs.FileExists(filePath)) {
            var residual = $"隔离区移动后文件仍存在，需人工复核。\n目标：{filePath}\n隔离区：{move.TrashPath}";
            await WriteDeletionAuditAsync(filePath, recursive: false, reason: "file_delete",
                BuildFilePlan(filePath, fileLength), 0, 0, 0, 1, "TrashResidual", cancellationToken,
                move.TrashPath, "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Error().WithText(residual).Build();
        }

        await WriteDeletionAuditAsync(filePath, recursive: false, reason: "file_delete",
            BuildFilePlan(filePath, fileLength), 0, 0, 0, 0, "SoftDeleted", cancellationToken,
            move.TrashPath, "file_delete").ConfigureAwait(false);
        _writeDefense.NotifyWriteComplete(filePath, null, "delete", FileOperationType.Delete);
        return ToolResultBuilder.Success()
            .WithText($"File moved to trash（保留 {retentionDays} 天）：{move.TrashPath}\n- 原文件：{filePath}\n- 保留至：{move.ExpiresAt:yyyy-MM-dd}")
            .Build();
    }

    /// <summary>构造单文件删除计划（仅供 file_delete 审计复用）。</summary>
    private static DeletionPlan BuildFilePlan(string filePath, long length) => new() {
        Target = filePath,
        IsDirectory = false,
        Files = [new PlannedFile(filePath, length)],
        Directories = [],
        TotalBytes = length,
        MaxFileBytes = length,
        ReparsePointCount = 0,
        IsIncomplete = false,
        Fingerprint = ComputePathFingerprint([filePath]),
    };
}