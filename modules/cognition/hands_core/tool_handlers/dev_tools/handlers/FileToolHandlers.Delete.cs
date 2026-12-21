namespace Tools.Handlers;

public partial class FileToolHandlers {
    /// <summary>删除指定文件 — 走统一删除事实、硬闸、预览、授权与执行后校验。</summary>
    /// <param name="file_path">文件路径，相对或绝对。</param>
    /// <param name="reason">删除原因（写入审计与主管审核）。</param>
    /// <param name="dry_run">只预览事实，不执行删除。</param>
    /// <param name="expected_fingerprint">Bypass 自确认指纹：取上一次预览返回的指纹，一致才执行。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>删除结果或预览事实。</returns>
    [McpTool(FileToolNameEnumConstants.FileDelete, "删除单文件（默认软删到 .jcc/trash；编译产物直接删除）", "file")]
    public async Task<ToolResult> FileDeleteAsync(
        [McpToolParameter("文件路径，相对或绝对")] string file_path,
        [McpToolParameter("删除原因（写入审计与主管审核）", Required = false)] string? reason = null,
        [McpToolParameter("Preview deletion facts without deleting (default: false)", Required = false, DefaultValue = "false")] bool dry_run = false,
        [McpToolParameter("Bypass 自确认指纹：取上一次预览返回的指纹，一致才执行", Required = false)] string? expected_fingerprint = null,
        CancellationToken cancellationToken = default) {
        var resolved = await ValidateAndResolveDeleteAsync(file_path, cancellationToken).ConfigureAwait(false);
        if (resolved.Error is not null) return resolved.Error;
        file_path = resolved.ResolvedPath;
        var projectRoot = _fs.GetCurrentDirectory();
        var fileLength = _fs.GetFileLength(file_path);
        var isBuildArtifact = DeletionFacts.IsBuildArtifactPath(file_path, projectRoot);
        var facts = _deletionFactsProvider.Compute(
            file_path,
            FeatureFlagCatalog.GetInt("DeletionScanMaxFiles"),
            FeatureFlagCatalog.GetInt("DeletionScanBudgetMs"));
        var plan = BuildFilePlan(file_path, fileLength);
        var job = DeletionJob.Create(plan, dry_run, isBuildArtifact, DeletionChannel.FileDelete);
        job.MarkEvaluated();
        var gateResult = await EvaluateDeleteGateAsync(file_path, reason, plan, job, facts, dry_run, expected_fingerprint, cancellationToken).ConfigureAwait(false);
        if (gateResult is not null) return gateResult;
        return await ExecuteFileDeleteAsync(file_path, fileLength, reason, plan, job, isBuildArtifact, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(string ResolvedPath, ToolResult? Error)> ValidateAndResolveDeleteAsync(string file_path, CancellationToken cancellationToken) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateStringLength(file_path, 4096, "file_path"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return (file_path, ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build());
        }
        var safety = await _writeDefense.ExecuteChainAsync(
            WriteDefenseOperation.FileDelete,
            file_path,
            null,
            FileOperationType.Delete,
            "deleting",
            ct: cancellationToken).ConfigureAwait(false);
        if (safety.Rejection is not null) return (file_path, safety.Rejection);
        file_path = safety.Context.ResolvedPath;
        var policyRejection = DeletionPathPolicy.Evaluate(file_path, _fs.GetCurrentDirectory());
        if (policyRejection is not null) return (file_path, ToolResultBuilder.Error().WithText(policyRejection).Build());
        if (_fs.FileExists(file_path)) return (file_path, null);
        RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
        var diagnostic = FileSuggestionHelper.BuildFileNotFoundDiagnostic(file_path, _fs);
        return (file_path, ToolResultBuilder.Error().WithText(diagnostic.FormattedMessage).WithDiagnostic(diagnostic).Build());
    }

    private async Task<ToolResult?> EvaluateDeleteGateAsync(string file_path, string? reason, DeletionPlan plan, DeletionJob job, DeletionFacts facts, bool dry_run, string? expected_fingerprint, CancellationToken cancellationToken) {
        var gate = DeletionHardGate.Evaluate(
            _deletionGate,
            facts,
            FeatureFlagCatalog.GetLong("DeletionWarnBytes"),
            FeatureFlagCatalog.GetInt("DeletionMaxFiles"),
            FeatureFlagCatalog.GetLong("DeletionCautionBytes"));
        if (gate.Verdict == DeletionGateVerdict.Block) {
            job.MarkRejected(gate.Reason, DeletionRejectionKind.HardGate);
            await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan, 0, 0, 0, 1, "Blocked:" + gate.Reason, cancellationToken, toolName: "file_delete").ConfigureAwait(false);
            return BuildFileDeleteRejected(file_path, gate.Reason, plan);
        }
        if (dry_run) {
            job.MarkPreview();
            return ToolResultBuilder.Success()
                .WithText(BuildDryRunText(plan, DeletionFacts.IsBuildArtifactPath(file_path, _fs.GetCurrentDirectory()), gate.Verdict == DeletionGateVerdict.Allow ? null : gate.Reason))
                .Build();
        }
        if (!string.IsNullOrWhiteSpace(expected_fingerprint) && !MatchesExpectedFingerprint(expected_fingerprint, plan)) {
            job.MarkAwaitingSelfConfirm();
            job.MarkBackToPreview("指纹与当前事实不一致");
            await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan, 0, 0, 0, 0, "Blocked:self-confirm", cancellationToken, toolName: "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Success().WithText(BuildSelfConfirmText(plan, expected_fingerprint)).Build();
        }
        return await AuthorizeDeletionAsync(file_path, reason, plan, job, dry_run, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ToolResult?> AuthorizeDeletionAsync(string file_path, string? reason, DeletionPlan plan, DeletionJob job, bool dry_run, CancellationToken cancellationToken) {
        if (PermissionApprovalScope.Source == PermissionGrantSource.Human) {
            job.MarkAwaitingApproval("人类在权限确认中批准", DeletionApprovalKind.Human);
            job.MarkApproved();
            return null;
        }
        if (PermissionModeScope.IsUnattended) {
            return await ReviewUnattendedDeletionAsync(job, "file_delete", reason,
                BuildFileDeleteArguments(file_path, dry_run), cancellationToken).ConfigureAwait(false);
        }
        job.MarkAwaitingApproval("等待人类在权限确认中批准");
        await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan, 0, 0, 0, 0, "Blocked:approval", cancellationToken, toolName: "file_delete").ConfigureAwait(false);
        return BuildApprovalRequiredMessage(job);
    }

    private async Task<ToolResult> ExecuteFileDeleteAsync(string file_path, long fileLength, string? reason, DeletionPlan plan, DeletionJob job, bool isBuildArtifact, CancellationToken cancellationToken) {
        var execution = ResolveFileExecution(isBuildArtifact);
        job.MarkExecuting(execution);
        if (!isBuildArtifact) {
            var backupResult = await BackupResolvedFileAsync(file_path, cancellationToken).ConfigureAwait(false);
            if (backupResult is not null) {
                job.MarkFailed("删除前备份失败");
                return backupResult;
            }
        }
        if (execution == DeletionExecutionState.SoftDelete) {
            var softResult = await SoftDeleteFileAsync(file_path, fileLength, reason, cancellationToken).ConfigureAwait(false);
            CompleteJob(job, softResult);
            return softResult;
        }
        var success = await _fileOperationService.DeleteFileAsync(file_path, cancellationToken).ConfigureAwait(false);
        if (!success) return FailDeleteExecution(file_path, job, "DeleteFileAsync 返回失败", "DeleteFailed",
            $"文件删除失败：{file_path}\n[诊断] 文件存在但删除失败，可能被其他进程锁定或无删除权限。", "文件可能被其他进程锁定或无删除权限。");
        if (_fs.FileExists(file_path)) return FailDeleteExecution(file_path, job, "执行后文件仍存在", "DeleteVerifyFailed",
            "删除命令返回成功，但文件仍然存在（执行后校验失败）。", "检查文件是否被其他进程锁定或路径大小写不一致。");
        job.MarkVerified();
        await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan, 1, 0, 0, 0,
            isBuildArtifact ? "DeletedBuildArtifact" : "Success", cancellationToken, toolName: "file_delete").ConfigureAwait(false);
        _writeDefense.NotifyWriteComplete(file_path, null, "delete", FileOperationType.Delete);
        return ToolResultBuilder.Success().WithText(
            isBuildArtifact ? $"编译产物已直接删除（不进入项目隔离区）：{file_path}" : $"文件已删除：{file_path}").Build();
    }

    private ToolResult FailDeleteExecution(string file_path, DeletionJob job, string failedReason, string code, string message, string hint) {
        RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
        job.MarkFailed(failedReason);
        return ToolResultBuilder.Error().WithText(message)
            .WithDiagnostic(ToolDiagnostic.Create(code, message,
                [new DiagnosticDetail("filePath", file_path)], [hint])).Build();
    }

    /// <summary>选择单文件执行策略 — 编译产物直删，普通数据按软删开关分流。</summary>
    private static DeletionExecutionState ResolveFileExecution(bool isBuildArtifact) {
        if (isBuildArtifact) return DeletionExecutionState.BuildArtifact;
        return FeatureFlagCatalog.GetBool(JccFeatureFlag.DeletionSoftDelete)
            ? DeletionExecutionState.SoftDelete
            : DeletionExecutionState.Physical;
    }

    private static string BuildFileDeleteArguments(string filePath, bool dryRun) =>
        $"file_path={filePath}; dry_run={dryRun}";


    /// <summary>删除前备份 — 只在 Approved 之后调用；失败则不执行删除。</summary>
    private async Task<ToolResult?> BackupResolvedFileAsync(string resolvedPath, CancellationToken cancellationToken) {
        var backup = await _writeDefense.ExecuteChainAsync(
            WriteDefenseOperation.FileDeleteBackup,
            resolvedPath,
            null,
            FileOperationType.Delete,
            "deleting",
            ct: cancellationToken).ConfigureAwait(false);
        return backup.Rejection;
    }

    /// <summary>文件软删除 — 移入隔离区并写审计；移动失败不物理删除。</summary>
    private async Task<ToolResult> SoftDeleteFileAsync(
        string filePath, long fileLength, string? reason, CancellationToken cancellationToken) {
        var retentionDays = Math.Max(1, FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays"));
        DeletionTrashService.TrashMoveResult move;
        try {
            move = await DeletionTrashService.MoveToTrashAsync(
                _fs, filePath, isDirectory: false, ComputePathFingerprint([filePath]), retentionDays).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            var failure = $"移入隔离区失败：{ex.Message}；未执行物理删除。\n目标：{filePath}";
            await WriteDeletionAuditAsync(filePath, recursive: false, reason,
                BuildFilePlan(filePath, fileLength), 0, 0, 1, 1, "TrashFailed", cancellationToken,
                toolName: "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Error().WithText(failure).Build();
        }

        if (_fs.FileExists(filePath)) {
            var residual = $"隔离区移动后文件仍存在，需人工复核。\n目标：{filePath}\n隔离区：{move.TrashPath}";
            await WriteDeletionAuditAsync(filePath, recursive: false, reason,
                BuildFilePlan(filePath, fileLength), 0, 0, 0, 1, "TrashResidual", cancellationToken,
                move.TrashPath, "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Error().WithText(residual).Build();
        }

        await WriteDeletionAuditAsync(filePath, recursive: false, reason,
            BuildFilePlan(filePath, fileLength), 0, 0, 0, 0, "SoftDeleted", cancellationToken,
            move.TrashPath, "file_delete").ConfigureAwait(false);
        _writeDefense.NotifyWriteComplete(filePath, null, "delete", FileOperationType.Delete);
        return ToolResultBuilder.Success()
            .WithText($"文件已移入项目隔离区（不是系统回收站，保留 {retentionDays} 天）：{move.TrashPath}\n- 原文件：{filePath}\n- 保留至：{move.ExpiresAt:yyyy-MM-dd}")
            .Build();
    }

    /// <summary>文件删除硬闸/策略拒绝 — 回显解析后事实，便于 AI 按事实调整。</summary>
    private static ToolResult BuildFileDeleteRejected(string target, string message, DeletionPlan plan) {
        var fullMessage = $"{message}\n{BuildPlanSummary(plan)}";
        return ToolResultBuilder.Error()
            .WithText(fullMessage)
            .WithDiagnostic(ToolDiagnostic.Create("FileDeleteRejected", fullMessage,
                [new DiagnosticDetail("target", target)],
                ["先执行 file_delete dry_run 查看解析后的事实；普通数据优先软删除（.jcc/trash）；已超硬阈目标由用户手动执行。"]))
            .Build();
    }

    /// <summary>构造单文件删除计划（审计/预览/主管共用）。</summary>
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
