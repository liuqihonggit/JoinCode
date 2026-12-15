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
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(file_path, "file_path"),
            ValidationHelper.ValidateStringLength(file_path, 4096, "file_path"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build();
        }

        // 只读防御链：UNC 拒绝 + 沙箱解析。备份属于副作用，必须等到 Approved 之后。
        var safety = await _writeDefense
            .Begin(file_path, null, FileOperationType.Delete, "deleting")
            .Then(_writeDefense.RejectUncPath)
            .Then(_writeDefense.ResolveSandboxAsync)
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        if (safety.Rejection is not null) return safety.Rejection;
        file_path = safety.Context.ResolvedPath;

        var projectRoot = _fs.GetCurrentDirectory();
        var policyRejection = DeletionPathPolicy.Evaluate(file_path, projectRoot);
        if (policyRejection is not null) {
            return ToolResultBuilder.Error().WithText(policyRejection).Build();
        }

        if (!_fs.FileExists(file_path)) {
            RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
            var diagnostic = FileSuggestionHelper.BuildFileNotFoundDiagnostic(file_path, _fs);
            return ToolResultBuilder.Error().WithText(diagnostic.FormattedMessage).WithDiagnostic(diagnostic).Build();
        }

        var fileLength = _fs.GetFileLength(file_path);
        var isBuildArtifact = DeletionFacts.IsBuildArtifactPath(file_path, projectRoot);
        var facts = new DeletionFactsProvider(_fs).Compute(
            file_path,
            FeatureFlagCatalog.GetInt("DeletionScanMaxFiles"),
            FeatureFlagCatalog.GetInt("DeletionScanBudgetMs"));
        var plan = BuildFilePlan(file_path, fileLength);
        var job = DeletionJob.Create(plan, dry_run, isBuildArtifact, DeletionChannel.FileDelete);
        job.MarkEvaluated();

        var gate = DeletionHardGate.Evaluate(
            facts,
            FeatureFlagCatalog.GetLong("DeletionWarnBytes"),
            FeatureFlagCatalog.GetInt("DeletionMaxFiles"),
            FeatureFlagCatalog.GetLong("DeletionCautionBytes"));
        if (gate.Verdict == DeletionGateVerdict.Block) {
            job.MarkRejected(gate.Reason, DeletionRejectionKind.HardGate);
            await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan,
                0, 0, 0, 1, "Blocked:" + gate.Reason, cancellationToken, toolName: "file_delete").ConfigureAwait(false);
            return BuildFileDeleteRejected(file_path, gate.Reason, plan);
        }

        if (dry_run) {
            job.MarkPreview();
            return ToolResultBuilder.Success()
                .WithText(BuildDryRunText(plan, isBuildArtifact, gate.Verdict == DeletionGateVerdict.Allow ? null : gate.Reason))
                .Build();
        }

        // 指纹可选断言：提供但与当前事实不一致 → 回显新事实，不执行（防清单漂移）。
        if (!string.IsNullOrWhiteSpace(expected_fingerprint) && !MatchesExpectedFingerprint(expected_fingerprint, plan)) {
            job.MarkAwaitingSelfConfirm();
            job.MarkBackToPreview("指纹与当前事实不一致");
            await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan,
                0, 0, 0, 0, "Blocked:self-confirm", cancellationToken, toolName: "file_delete").ConfigureAwait(false);
            return ToolResultBuilder.Success().WithText(BuildSelfConfirmText(plan, expected_fingerprint)).Build();
        }

        // 授权闸门：人类 Ask 批准直接执行；无人值守由主管审核；其余需人类授权。
        if (PermissionApprovalScope.Source == PermissionGrantSource.Human) {
            job.MarkAwaitingApproval("人类在权限确认中批准", DeletionApprovalKind.Human);
            job.MarkApproved();
        } else if (PermissionModeScope.IsUnattended) {
            var supervisorResult = await ReviewUnattendedDeletionAsync(job, "file_delete", reason,
                BuildFileDeleteArguments(file_path, dry_run), cancellationToken).ConfigureAwait(false);
            if (supervisorResult is not null) return supervisorResult;

        } else {
            job.MarkAwaitingApproval("等待人类在权限确认中批准");
            await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan,
                0, 0, 0, 0, "Blocked:approval", cancellationToken, toolName: "file_delete").ConfigureAwait(false);
            return BuildApprovalRequiredMessage(job);
        }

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
        if (!success) {
            RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
            var deleteMsg = $"文件删除失败：{file_path}\n[诊断] 文件存在但删除失败，可能被其他进程锁定或无删除权限。";
            job.MarkFailed("DeleteFileAsync 返回失败");
            return ToolResultBuilder.Error().WithText(deleteMsg)
                .WithDiagnostic(ToolDiagnostic.Create("DeleteFailed", deleteMsg,
                    [new DiagnosticDetail("filePath", file_path)],
                    ["文件可能被其他进程锁定或无删除权限。"])).Build();
        }

        // ── 执行后校验：文件必须真的不存在（ADR 0213）──
        if (_fs.FileExists(file_path)) {
            RecordFileMetrics(FileOperationType.Delete, FileOperationResult.Failed);
            const string stillExistsMessage = "删除命令返回成功，但文件仍然存在（执行后校验失败）。";
            job.MarkPartial("执行后文件仍存在");
            return ToolResultBuilder.Error().WithText(stillExistsMessage)
                .WithDiagnostic(ToolDiagnostic.Create("DeleteVerifyFailed", stillExistsMessage,
                    [new DiagnosticDetail("filePath", file_path)],
                    ["检查文件是否被其他进程锁定或路径大小写不一致。"])).Build();
        }

        job.MarkVerified();
        await WriteDeletionAuditAsync(file_path, recursive: false, reason, plan,
            1, 0, 0, 0, isBuildArtifact ? "DeletedBuildArtifact" : "Success", cancellationToken,
            toolName: "file_delete").ConfigureAwait(false);

        _writeDefense.NotifyWriteComplete(file_path, null, "delete", FileOperationType.Delete);
        return ToolResultBuilder.Success().WithText(
            isBuildArtifact ? $"编译产物已直接删除（不进入项目隔离区）：{file_path}" : $"文件已删除：{file_path}").Build();
    }

    /// <summary>选择单文件执行策略 — 编译产物直删，普通数据按软删开关分流。</summary>
    private static DeletionExecutionState ResolveFileExecution(bool isBuildArtifact) {
        if (isBuildArtifact) return DeletionExecutionState.BuildArtifact;
        return FeatureFlagCatalog.GetBool("DeletionSoftDelete")
            ? DeletionExecutionState.SoftDelete
            : DeletionExecutionState.Physical;
    }

    private static string BuildFileDeleteArguments(string filePath, bool dryRun) =>
        $"file_path={filePath}; dry_run={dryRun}";


    /// <summary>删除前备份 — 只在 Approved 之后调用；失败则不执行删除。</summary>
    private async Task<ToolResult?> BackupResolvedFileAsync(string resolvedPath, CancellationToken cancellationToken) {
        var backup = await _writeDefense
            .Begin(resolvedPath, null, FileOperationType.Delete, "deleting")
            .Then(_writeDefense.BackupBeforeWriteAsync)
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);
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