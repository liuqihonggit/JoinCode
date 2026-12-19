namespace Tools.Handlers;

/// <summary>
/// 结构化删除工具（delete_path）— ADR 0213。
/// <para>
/// AI 只提交结构化删除意图（路径/是否递归/原因/干跑），由本工具完成：
/// 路径规范化 → 沙箱解析 → 逐层枚举（跳过并统计 ReparsePoint）→ 计量 → 硬闸 →
/// 逐项删除（不经 PowerShell/Remove-Item）→ 执行后校验 → 审计。
/// 目录删除不再依赖 <c>Remove-Item -Recurse</c>，从根上避开 PowerShell 5.1/7.x 的
/// junction 跟随与 -Include/-Filter 误删问题（PowerShell #26913 / #16153 / #8211）。
/// </para>
/// </summary>
public partial class FileToolHandlers {
    /// <summary>结构化删除：删除文件或目录，执行前枚举固化对象列表。</summary>
    /// <param name="path">文件或目录路径（相对或绝对）。</param>
    /// <param name="recursive">目录是否递归删除；false 时只允许空目录。</param>
    /// <param name="reason">删除原因（写入审计）。</param>
    /// <param name="dry_run">只预览事实，不执行删除。</param>
    /// <param name="expected_fingerprint">Bypass/Unattended 自确认指纹（取自上一次预览）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>删除结果或预览事实。</returns>
    [McpTool(FileToolNameEnumConstants.DeletePath, "结构化删除文件/目录：先枚举并回显容量；普通数据默认软删到 .jcc/trash，编译产物直接删除", "file")]
    public async Task<ToolResult> DeletePathAsync(
        [McpToolParameter("File or directory path, relative or absolute")] string path,
        [McpToolParameter("Allow recursive directory deletion (default: false)", Required = false, DefaultValue = "false")] bool recursive = false,
        [McpToolParameter("Human-readable reason for the deletion (written to audit log)", Required = false)] string? reason = null,
        [McpToolParameter("Preview deletion facts without deleting (default: false)", Required = false, DefaultValue = "false")] bool dry_run = false,
        [McpToolParameter("Bypass 自确认指纹：取上一次预览返回的指纹，一致才执行", Required = false)] string? expected_fingerprint = null,
        CancellationToken cancellationToken = default) {
        var resolved = await ValidateAndResolveDeletePathAsync(path, cancellationToken).ConfigureAwait(false);
        if (resolved.Error is not null) return resolved.Error;
        var target = resolved.Target;
        var isBuildArtifact = DeletionFacts.IsBuildArtifactPath(target, _fs.GetCurrentDirectory());
        var planResult = BuildPlanForDeletePath(target, recursive, isBuildArtifact);
        if (planResult.Error is not null) return planResult.Error;
        var plan = planResult.Plan ?? throw new InvalidOperationException("删除计划为空但未返回错误");
        var job = DeletionJob.Create(plan, dry_run, isBuildArtifact, DeletionChannel.DeletePath);
        job.MarkEvaluated();
        var early = await EvaluateAndAuthorizePathDeleteAsync(target, path, recursive, reason, plan, job, isBuildArtifact, dry_run, expected_fingerprint, cancellationToken).ConfigureAwait(false);
        if (early is not null) return early;
        return await ExecutePathDeletionAsync(target, path, recursive, reason, plan, job, isBuildArtifact, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(string Target, ToolResult? Error)> ValidateAndResolveDeletePathAsync(string path, CancellationToken cancellationToken) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(path, "path"),
            ValidationHelper.ValidateStringLength(path, 4096, "path"));
        if (validationError != null) {
            var validationDiag = BuildValidationErrorDiagnostic(validationError);
            return (path, ToolResultBuilder.Error().WithText(validationDiag.FormattedMessage).WithDiagnostic(validationDiag).Build());
        }
        var safety = await _writeDefense
            .Begin(path, null, FileOperationType.Delete, "deleting")
            .Then(_writeDefense.RejectUncPath)
            .Then(_writeDefense.ResolveSandboxAsync)
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        if (safety.Rejection is not null) return (path, safety.Rejection);
        var target = safety.Context.ResolvedPath;
        var policyRejection = DeletionPathPolicy.Evaluate(target, _fs.GetCurrentDirectory());
        return policyRejection is not null ? (target, BuildDeletePathError(target, policyRejection)) : (target, null);
    }

    private (DeletionPlan? Plan, ToolResult? Error) BuildPlanForDeletePath(string target, bool recursive, bool isBuildArtifact) {
        DeletionPlan plan;
        try {
            plan = BuildDeletionPlan(_fs, target, recursive,
                isBuildArtifact ? int.MaxValue : FeatureFlagCatalog.GetInt("DeletionScanMaxFiles"),
                isBuildArtifact ? 120_000 : FeatureFlagCatalog.GetInt("DeletionScanBudgetMs"));
        } catch (UnauthorizedAccessException) {
            return (null, BuildDeletePathError(target, "枚举不完整：访问被拒绝（权限不足），已阻断删除。"));
        } catch (IOException ex) {
            return (null, BuildDeletePathError(target, $"枚举不完整：{ex.Message}，已阻断删除。"));
        }
        return plan.Error is not null ? (plan, BuildDeletePathError(target, plan.Error, plan)) : (plan, null);
    }

    private async Task<ToolResult?> EvaluateAndAuthorizePathDeleteAsync(string target, string path, bool recursive, string? reason, DeletionPlan plan, DeletionJob job, bool isBuildArtifact, bool dry_run, string? expected_fingerprint, CancellationToken cancellationToken) {
        var facts = ToDeletionFacts(plan, isBuildArtifact);
        var gate = DeletionHardGate.Evaluate(_deletionGate, facts,
            FeatureFlagCatalog.GetLong("DeletionWarnBytes"),
            FeatureFlagCatalog.GetInt("DeletionMaxFiles"),
            FeatureFlagCatalog.GetLong("DeletionCautionBytes"));
        if (dry_run) {
            job.MarkPreview();
            return ToolResultBuilder.Success().WithText(BuildDryRunText(plan, isBuildArtifact, gate.Verdict == DeletionGateVerdict.Allow ? null : gate.Reason)).Build();
        }
        if (gate.Verdict == DeletionGateVerdict.Block) {
            job.MarkRejected(gate.Reason, DeletionRejectionKind.HardGate);
            await WriteDeletionAuditAsync(target, recursive, reason, plan, 0, 0, 0, 0, "Blocked:" + gate.Reason, cancellationToken).ConfigureAwait(false);
            return BuildDeletePathError(target, gate.Reason, plan);
        }
        if (!string.IsNullOrWhiteSpace(expected_fingerprint) && !MatchesExpectedFingerprint(expected_fingerprint, plan)) {
            job.MarkAwaitingSelfConfirm();
            job.MarkBackToPreview("指纹与当前事实不一致");
            await WriteDeletionAuditAsync(target, recursive, reason, plan, 0, 0, 0, 0, "Blocked:self-confirm", cancellationToken).ConfigureAwait(false);
            return ToolResultBuilder.Success().WithText(BuildSelfConfirmText(plan, expected_fingerprint)).Build();
        }
        return await AuthorizePathDeletionAsync(target, path, recursive, reason, plan, job, dry_run, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ToolResult?> AuthorizePathDeletionAsync(string target, string path, bool recursive, string? reason, DeletionPlan plan, DeletionJob job, bool dry_run, CancellationToken cancellationToken) {
        if (PermissionApprovalScope.Source == PermissionGrantSource.Human) {
            job.MarkAwaitingApproval("人类在权限确认中批准", DeletionApprovalKind.Human);
            job.MarkApproved();
            return null;
        }
        if (PermissionModeScope.IsUnattended) {
            return await ReviewUnattendedDeletionAsync(job, "delete_path", reason,
                BuildDeletePathArguments(path, recursive, dry_run), cancellationToken).ConfigureAwait(false);
        }
        job.MarkAwaitingApproval("等待人类在权限确认中批准");
        await WriteDeletionAuditAsync(target, recursive, reason, plan, 0, 0, 0, 0, "Blocked:approval", cancellationToken).ConfigureAwait(false);
        return BuildApprovalRequiredMessage(job);
    }

    private async Task<ToolResult> ExecutePathDeletionAsync(string target, string path, bool recursive, string? reason, DeletionPlan plan, DeletionJob job, bool isBuildArtifact, CancellationToken cancellationToken) {
        if (isBuildArtifact) {
            job.MarkExecuting(DeletionExecutionState.BuildArtifact);
            var buildResult = await DeleteBuildArtifactAsync(plan, reason, cancellationToken).ConfigureAwait(false);
            CompleteJob(job, buildResult);
            return buildResult;
        }
        if (FeatureFlagCatalog.GetBool("DeletionSoftDelete")) {
            job.MarkExecuting(DeletionExecutionState.SoftDelete);
            var softResult = await SoftDeletePathAsync(target, recursive, reason, plan, cancellationToken).ConfigureAwait(false);
            CompleteJob(job, softResult);
            return softResult;
        }
        job.MarkExecuting(DeletionExecutionState.Physical);
        return await ExecutePhysicalPathDeleteAsync(target, recursive, reason, plan, job, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ToolResult> ExecutePhysicalPathDeleteAsync(string target, bool recursive, string? reason, DeletionPlan plan, DeletionJob job, CancellationToken cancellationToken) {
        var deletedFiles = 0;
        var deletedDirectories = 0;
        var failures = new List<string>();
        foreach (var file in plan.Files) {
            try { _fs.DeleteFile(file.Path); deletedFiles++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add($"{file.Path}: {ex.Message}"); }
        }
        foreach (var directory in plan.Directories.OrderByDescending(static dir => dir.Length).ToList()) {
            try { _fs.DeleteDirectory(directory, recursive: false); deletedDirectories++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add($"{directory}: {ex.Message}"); }
        }
        var remaining = CountRemaining(_fs, target, plan.IsDirectory);
        var result = failures.Count == 0 && remaining == 0 ? "Success" : "Partial";
        await WriteDeletionAuditAsync(target, recursive, reason, plan, deletedFiles, deletedDirectories, failures.Count, remaining, result, cancellationToken).ConfigureAwait(false);
        return BuildPhysicalDeleteResult(target, job, plan, deletedFiles, deletedDirectories, remaining, failures);
    }

    private static ToolResult BuildPhysicalDeleteResult(string target, DeletionJob job, DeletionPlan plan, int deletedFiles, int deletedDirectories, int remaining, List<string> failures) {
        var summary = BuildPlanSummary(plan);
        if (failures.Count == 0 && remaining == 0) {
            job.MarkVerified();
            return ToolResultBuilder.Success()
                .WithText($"删除完成：{summary}\n- 已删除文件：{deletedFiles}\n- 已删除目录：{deletedDirectories}\n- 残留：0").Build();
        }
        job.MarkPartial($"失败 {failures.Count}，残留 {remaining}");
        var failureText = failures.Count == 0 ? "(无)" : string.Join("\n", failures.Select(static item => "  - " + item));
        var message = $"删除未完全成功：{summary}\n- 已删除文件：{deletedFiles}\n- 已删除目录：{deletedDirectories}"
            + $"\n- 失败：{failures.Count}\n{failureText}\n- 残留对象：{remaining}";
        return ToolResultBuilder.Error().WithText(message)
            .WithDiagnostic(ToolDiagnostic.Create("DeletePathPartial", message,
                [new DiagnosticDetail("target", target), new DiagnosticDetail("remaining", remaining.ToString(CultureInfo.InvariantCulture))],
                ["检查失败清单中的锁定/权限问题；残留对象需人工复核后再删除。"])).Build();
    }


    /// <summary>构建删除计划 — 逐层枚举，显式跳过 ReparsePoint，禁止 recursive=false 删非空目录。</summary>
    private static DeletionPlan BuildDeletionPlan(IFileSystem fs, string target, bool recursive, int maxFiles, int budgetMs) {
        var isDirectory = fs.DirectoryExists(target);
        if (!isDirectory && !fs.FileExists(target)) return EmptyPlan(target, isDirectory, "目标不存在（无可删之物）。");
        if (fs.GetFileAttributes(target).HasFlag(FileAttributes.ReparsePoint)) {
            return EmptyPlan(target, isDirectory, "删除目标本身是符号链接/junction（ReparsePoint），拒绝删除。");
        }
        if (!isDirectory) return BuildSingleFilePlan(fs, target);
        if (!recursive) return BuildNonRecursiveDirectoryPlan(fs, target);
        return BuildRecursiveDirectoryPlan(fs, target, maxFiles, budgetMs);
    }

    private static DeletionPlan BuildSingleFilePlan(IFileSystem fs, string target) {
        var length = fs.GetFileLength(target);
        return new DeletionPlan {
            Target = target, IsDirectory = false, Files = [new PlannedFile(target, length)], Directories = [],
            TotalBytes = length, MaxFileBytes = length, ReparsePointCount = 0, IsIncomplete = false,
            Fingerprint = ComputePathFingerprint([target]),
        };
    }

    private static DeletionPlan BuildNonRecursiveDirectoryPlan(IFileSystem fs, string target) {
        var hasEntries = fs.EnumerateFiles(target, "*", SearchOption.TopDirectoryOnly).Any()
            || fs.EnumerateDirectories(target, "*", SearchOption.TopDirectoryOnly).Any();
        if (hasEntries) {
            return EmptyPlan(target, true, "目录非空；recursive=false 只允许删除空目录。请开启 recursive 或先人工确认内容。");
        }
        return new DeletionPlan {
            Target = target, IsDirectory = true, Files = [], Directories = [target],
            TotalBytes = 0, MaxFileBytes = 0, ReparsePointCount = 0, IsIncomplete = false,
            Fingerprint = ComputePathFingerprint([target]),
        };
    }

    private static DeletionPlan BuildRecursiveDirectoryPlan(IFileSystem fs, string target, int maxFiles, int budgetMs) {
        var files = new List<PlannedFile>();
        var directories = new List<string>();
        var reparsePointCount = 0;
        var incomplete = false;
        var allPaths = new List<string>();
        var pending = new Stack<string>();
        pending.Push(target);
        var scanLimit = Math.Max(1, maxFiles);
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1, budgetMs));
        var budgetExceeded = false;
        while (pending.Count > 0) {
            if (DateTime.UtcNow >= deadline || files.Count >= scanLimit) {
                budgetExceeded = true;
                break;
            }
            var current = pending.Pop();
            directories.Add(current);
            allPaths.Add(current);
            foreach (var subDirectory in fs.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly)) {
                allPaths.Add(subDirectory);
                if (HasReparsePoint(fs, subDirectory)) {
                    reparsePointCount++;
                    continue;
                }
                pending.Push(subDirectory);
            }
            foreach (var file in fs.EnumerateFiles(current, "*", SearchOption.TopDirectoryOnly)) {
                allPaths.Add(file);
                if (HasReparsePoint(fs, file)) {
                    reparsePointCount++;
                    continue;
                }
                try {
                    files.Add(new PlannedFile(file, fs.GetFileLength(file)));
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    incomplete = true;
                }
            }
        }
        if (files.Count >= scanLimit || DateTime.UtcNow >= deadline) budgetExceeded = true;
        return new DeletionPlan {
            Target = target, IsDirectory = true, Files = files, Directories = directories,
            TotalBytes = files.Sum(static file => file.Length),
            MaxFileBytes = files.Count == 0 ? 0 : files.Max(static file => file.Length),
            ReparsePointCount = reparsePointCount, IsIncomplete = incomplete || budgetExceeded,
            Fingerprint = ComputePathFingerprint(allPaths),
        };
    }

    private static DeletionPlan EmptyPlan(string target, bool isDirectory, string error) => new() {
        Target = target,
        IsDirectory = isDirectory,
        Files = [],
        Directories = [],
        TotalBytes = 0,
        MaxFileBytes = 0,
        ReparsePointCount = 0,
        IsIncomplete = false,
        Fingerprint = ComputePathFingerprint([]),
        Error = error,
    };

    /// <summary>把不可变删除计划映射为统一事实 — 硬闸、主管与审计共用同一份字段。</summary>
    private static DeletionFacts ToDeletionFacts(DeletionPlan plan, bool isBuildArtifact) => new() {
        TargetPath = plan.Target,
        TotalBytes = plan.TotalBytes,
        FileCount = plan.Files.Count,
        DirectoryCount = plan.IsDirectory ? Math.Max(0, plan.Directories.Count - 1) : 0,
        ReparsePointCount = plan.ReparsePointCount,
        IsIncomplete = plan.IsIncomplete,
        IsLowerBound = plan.IsIncomplete,
        MaxFileBytes = plan.MaxFileBytes,
        IsBuildArtifact = isBuildArtifact,
        Status = DeletionPathStatus.Found,
        Fingerprint = plan.Fingerprint,
    };

    /// <summary>执行后校验 — 重新枚举目标根，统计残留对象数。</summary>
    private static int CountRemaining(IFileSystem fs, string target, bool isDirectory) {
        try {
            if (!isDirectory) return fs.FileExists(target) ? 1 : 0;
            if (!fs.DirectoryExists(target)) return 0;
            return fs.GetFiles(target, "*", SearchOption.AllDirectories).Length
                + fs.EnumerateDirectories(target, "*", SearchOption.AllDirectories).Count();
        } catch {
            return -1; // 无法核验：按残留未知处理，消息里显示 -1
        }
    }

    private static string BuildPlanSummary(DeletionPlan plan) =>
        $"- 目标：{plan.Target}（{(plan.IsDirectory ? "目录" : "文件")}）"
        + $"\n- 规模：{plan.Files.Count} 文件 / {plan.Directories.Count} 目录 / {DeletionFacts.FormatBytes(plan.TotalBytes)}"
        + $"\n- 指纹：{plan.Fingerprint}（清单变化即变化，可用来确认前后一致）";

    /// <summary>干跑预览 — 事实 + 下一步 + 硬闸提示；编译产物提示直接删除，普通数据提示软删除。</summary>
    private static string BuildDryRunText(DeletionPlan plan, bool isBuildArtifact, string? gateWarning) {
        var retentionDays = FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays");
        var nextStep = isBuildArtifact
            ? "确认无误后去掉 dry_run 重试；编译产物将直接物理删除，不进入项目隔离区"
            : $"确认无误后去掉 dry_run 重试；默认先移入项目隔离区 .jcc/trash（保留 {retentionDays} 天，可恢复）";
        var warning = string.IsNullOrWhiteSpace(gateWarning)
            ? string.Empty
            : $"\n- 硬闸提示：{gateWarning}（dry_run 只预览，执行时会被阻断）";
        return $"删除预览（未执行，未改动任何文件）\n{BuildPlanSummary(plan)}\n- 下一步：{nextStep}{warning}";
    }

    /// <summary>自确认比对 — 指纹必须与当前枚举事实完全一致，空值/差异一律视为未确认。</summary>
    private static bool MatchesExpectedFingerprint(string? expectedFingerprint, DeletionPlan plan) =>
        !string.IsNullOrWhiteSpace(expectedFingerprint)
        && string.Equals(expectedFingerprint, plan.Fingerprint, StringComparison.OrdinalIgnoreCase);

    /// <summary>自确认预览 — 回显事实与真实指纹，要求调用方带指纹二次调用才执行。</summary>
    private static string BuildSelfConfirmText(DeletionPlan plan, string? providedFingerprint) {
        var status = string.IsNullOrWhiteSpace(providedFingerprint)
            ? "首次调用，未提供 expected_fingerprint"
            : $"提供的指纹与当前事实不一致（provided={providedFingerprint}）";
        return $"删除自确认（尚未执行删除）\n{BuildPlanSummary(plan)}"
            + $"\n- 状态：{status}"
            + $"\n- 下一步：确认上面事实无误后，带 expected_fingerprint=\"{plan.Fingerprint}\" 再次调用才会执行；"
            + "未带或不一致不会删除任何文件。";
    }

    /// <summary>无人值守删除审核 — 批准/不可用返回 null（放行）；拒绝返回错误；needPreview 返回只读预览。</summary>
    private async Task<ToolResult?> ReviewUnattendedDeletionAsync(
        DeletionJob job, string toolName, string? reason, string argumentsSummary, CancellationToken cancellationToken) {
        var supervisor = _deletionSupervisor;
        if (supervisor is null) {
            job.MarkAwaitingApproval("AI 主管不可用（未装配），按硬闸放行", DeletionApprovalKind.SupervisorUnavailable);
            job.MarkApproved();
            return null;
        }

        var decision = await supervisor.ReviewAsync(new DeletionSupervisorRequest {
            ToolName = toolName,
            Facts = ToReviewFacts(job),
            Reason = reason,
            ArgumentsSummary = argumentsSummary,
        }, cancellationToken).ConfigureAwait(false);
        if (decision is null) {
            job.MarkAwaitingApproval("AI 主管不可用（超时/解析失败），按硬闸放行", DeletionApprovalKind.SupervisorUnavailable);
            job.MarkApproved();
            return null;
        }

        switch (decision.Verdict) {
            case DeletionReviewVerdict.Approve:
                job.MarkAwaitingApproval("AI 主管批准", DeletionApprovalKind.Supervisor);
                job.MarkApproved();
                return null;
            case DeletionReviewVerdict.NeedPreview:
                job.MarkPreview(decision.Reason);
                return BuildSupervisorPreview(job, decision.Reason);
            default:
                job.MarkRejected(decision.Reason, DeletionRejectionKind.SupervisorRejected);
                return BuildSupervisorRejected(job, decision.Reason);
        }
    }

    /// <summary>主管要求先预览 — 返回只读事实，不执行删除。</summary>
    private static ToolResult BuildSupervisorPreview(DeletionJob job, string reason) {
        var message = $"AI 主管要求先预览删除事实（未执行删除）：{reason}\n"
            + BuildDryRunText(job.Plan, job.IsBuildArtifact, null);
        return ToolResultBuilder.Success().WithText(message).Build();
    }

    /// <summary>主管拒绝 — 回显理由与解析后事实，便于 AI 调整范围。</summary>
    private static ToolResult BuildSupervisorRejected(DeletionJob job, string reason) {
        var message = $"⛔ AI 主管拒绝删除（{reason}）\n{BuildPlanSummary(job.Plan)}"
            + "\n- 下一步：先 dry_run 查看事实；缩小范围后重试；或把事实报告给用户。";
        return ToolResultBuilder.Error()
            .WithText(message)
            .WithDiagnostic(ToolDiagnostic.Create("DeletionSupervisorRejected", message,
                [new DiagnosticDetail("target", job.Plan.Target), new DiagnosticDetail("verdict", "Reject")],
                ["调整范围后重试；先 dry_run 查看当前事实。"]))
            .Build();
    }

    /// <summary>把删除作业映射为主管审核事实 — 与硬闸、审计共用同一套字段。</summary>
    private static DeletionReviewFacts ToReviewFacts(DeletionJob job) => new() {
        TargetPath = job.Plan.Target,
        TotalBytes = job.Plan.TotalBytes,
        FileCount = job.Plan.Files.Count,
        DirectoryCount = job.Plan.IsDirectory ? Math.Max(0, job.Plan.Directories.Count - 1) : 0,
        ReparsePointCount = job.Plan.ReparsePointCount,
        IsIncomplete = job.Plan.IsIncomplete,
        IsBuildArtifact = job.IsBuildArtifact,
        IsLowerBound = job.Plan.IsIncomplete,
        Fingerprint = job.Plan.Fingerprint,
    };

    private static ToolResult BuildDeletePathError(string target, string message, DeletionPlan? plan = null) {
        var fullMessage = plan is null
            ? $"{message}\n目标：{target}"
            : $"{message}\n{BuildPlanSummary(plan)}";
        return ToolResultBuilder.Error()
            .WithText(fullMessage)
            .WithDiagnostic(ToolDiagnostic.Create("DeletePathRejected", fullMessage,
                [new DiagnosticDetail("target", target)],
                ["先执行 delete_path dry_run 查看解析后的绝对路径/容量/文件数；能软删除的优先使用默认软删除（.jcc/trash）；已超硬阈的目标由用户手动执行。"]))
            .Build();
    }

    /// <summary>完成作业：执行结果映射到 Verified/Partial。</summary>
    private static void CompleteJob(DeletionJob job, ToolResult result) {
        if (result.IsError) {
            job.MarkPartial("执行返回错误，详见结果");
        } else {
            job.MarkVerified();
        }
    }

    /// <summary>Ask 统一闸门 — 未获人类批准时返回待授权状态，不执行任何删除。</summary>
    private static ToolResult BuildApprovalRequiredMessage(DeletionJob job) {
        var retentionDays = FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays");
        var action = job.IsBuildArtifact
            ? "编译产物将直接物理删除（不进入项目隔离区）"
            : $"默认软删除到 .jcc/trash（保留 {retentionDays} 天，可恢复）";
        var message = $"⛔ 删除需要人类授权（当前未获批准）\n- 作业：{job.JobId}\n- 状态轨迹：{job.StateTrail}\n{BuildPlanSummary(job.Plan)}"
            + $"\n- 下一步：让用户在权限确认中批准；{action}"
            + "\n- 预览：先调用 delete_path dry_run 查看解析事实；AI 不得自证。";
        return ToolResultBuilder.Error().WithText(message)
            .WithDiagnostic(ToolDiagnostic.Create("DeletionApprovalRequired", message,
                [
                    new DiagnosticDetail("target", job.Plan.Target),
                    new DiagnosticDetail("jobId", job.JobId),
                    new DiagnosticDetail("stateTrail", job.StateTrail),
                ],
                ["在 Ask 模式由用户确认后重试；不要用 mcp_call 或自算 hash 绕过。"]))
            .Build();
    }

    private static bool HasReparsePoint(IFileSystem fs, string path) {
        try { return fs.GetFileAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch { return true; } // 无法判定按命中处理（fail-closed）
    }

    private static string BuildDeletePathArguments(string path, bool recursive, bool dryRun) =>
        $"path={path}; recursive={recursive}; dry_run={dryRun}";

    private static string ComputePathFingerprint(IReadOnlyList<string> paths) {
        if (paths.Count == 0) {
            return "sha256:" + Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant();
        }
        var sorted = paths.OrderBy(static path => path, StringComparer.OrdinalIgnoreCase);
        var payload = Encoding.UTF8.GetBytes(string.Join('\n', sorted));
        return "sha256:" + Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    }

    private async Task WriteDeletionAuditAsync(
        string target, bool recursive, string? reason, DeletionPlan plan,
        int deletedFiles, int deletedDirectories, int failed, int remaining, string result,
        CancellationToken cancellationToken, string? trashPath = null, string toolName = "delete_path") {
        try {
            var auditDirectory = Path.Combine(_fs.GetCurrentDirectory(), ".jcc", "audit");
            _fs.CreateDirectory(auditDirectory);
            var auditPath = Path.Combine(auditDirectory, $"deletion-{DateTimeOffset.UtcNow:yyyy-MM-dd}.jsonl");
            var entry = new DeletionAuditEntry(
                DateTimeOffset.UtcNow, toolName, target, recursive, reason,
                plan.TotalBytes, plan.Files.Count, plan.Directories.Count, plan.ReparsePointCount,
                plan.IsIncomplete, plan.Fingerprint, deletedFiles, deletedDirectories, failed, remaining, result,
                trashPath);
            var line = RelaxedJsonSerializer.Serialize(entry, DeletionAuditJsonContext.Default);
            await _fs.AppendAllText(auditPath, line + Environment.NewLine).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _logger?.LogWarning(ex, "删除审计写入失败: {Target}", target);
        }
        _ = cancellationToken;
    }

    /// <summary>软删除 — 移动到隔离区并写审计；移动失败不物理删除。</summary>
    private async Task<ToolResult> SoftDeletePathAsync(
        string target, bool recursive, string? reason, DeletionPlan plan, CancellationToken cancellationToken) {
        var retentionDays = Math.Max(1, FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays"));
        DeletionTrashService.TrashMoveResult move;
        try {
            move = await DeletionTrashService.MoveToTrashAsync(
                _fs, plan.Target, plan.IsDirectory, plan.Fingerprint, retentionDays).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            var failure = $"移入隔离区失败：{ex.Message}；未执行物理删除。\n目标：{target}";
            await WriteDeletionAuditAsync(target, recursive, reason, plan,
                0, 0, 1, 1, "TrashFailed", cancellationToken).ConfigureAwait(false);
            return ToolResultBuilder.Error().WithText(failure).Build();
        }

        var remaining = CountRemaining(_fs, target, plan.IsDirectory);
        await WriteDeletionAuditAsync(target, recursive, reason, plan,
            0, 0, 0, remaining, "SoftDeleted", cancellationToken, move.TrashPath).ConfigureAwait(false);

        var message = $"已移入项目隔离区（不是系统回收站，保留 {retentionDays} 天）：{move.TrashPath}"
            + $"\n- 原目标：{target}\n- 保留至：{move.ExpiresAt:yyyy-MM-dd}\n- 残留：{remaining}";
        if (remaining == 0) {
            return ToolResultBuilder.Success().WithText(message).Build();
        }

        return ToolResultBuilder.Error().WithText(message + "\n- 隔离区移动后原目标仍存在，需人工复核。")
            .WithDiagnostic(ToolDiagnostic.Create("DeletePathTrashResidual", message,
                [new DiagnosticDetail("target", target), new DiagnosticDetail("trashPath", move.TrashPath)],
                ["检查原目标是否被其他进程占用或移动只完成了一部分。"]))
            .Build();
    }

    /// <summary>编译产物直删 — 不进入隔离区，直接物理删除。</summary>
    private async Task<ToolResult> DeleteBuildArtifactAsync(DeletionPlan plan, string? reason, CancellationToken cancellationToken) {
        try {
            if (plan.IsDirectory) {
                _fs.DeleteDirectory(plan.Target, recursive: true);
            } else {
                _fs.DeleteFile(plan.Target);
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            await WriteDeletionAuditAsync(plan.Target, false, reason, plan,
                0, 0, 1, 1, "BuildArtifactDeleteFailed", cancellationToken).ConfigureAwait(false);
            return ToolResultBuilder.Error()
                .WithText($"编译产物直删失败：{ex.Message}\n目标：{plan.Target}") .Build();
        }

        var remaining = CountRemaining(_fs, plan.Target, plan.IsDirectory);
        await WriteDeletionAuditAsync(plan.Target, false, reason, plan,
            plan.Files.Count, plan.Directories.Count, 0, remaining, "DeletedBuildArtifact", cancellationToken)
            .ConfigureAwait(false);
        var summary = BuildPlanSummary(plan);
        if (remaining == 0) {
            return ToolResultBuilder.Success()
                .WithText($"编译产物已直接删除（不进入项目隔离区）：{summary}")
                .Build();
        }

        return ToolResultBuilder.Error()
            .WithText($"编译产物直删后仍有残留：{summary}\n- 残留对象：{remaining}")
            .Build();
    }
}

/// <summary>删除审计条目 — 记录意图、事实、指纹与执行结果（ADR 0213）。</summary>
/// <param name="Timestamp">时间。</param>
/// <param name="Tool">工具名。</param>
/// <param name="Target">目标路径。</param>
/// <param name="Recursive">是否递归。</param>
/// <param name="Reason">删除原因。</param>
/// <param name="TotalBytes">总字节。</param>
/// <param name="FileCount">文件数。</param>
/// <param name="DirectoryCount">目录数。</param>
/// <param name="ReparsePointCount">ReparsePoint 命中数。</param>
/// <param name="IsIncomplete">枚举是否不完整。</param>
/// <param name="Fingerprint">清单指纹。</param>
/// <param name="DeletedFiles">成功删除文件数。</param>
/// <param name="DeletedDirectories">成功删除目录数。</param>
/// <param name="Failed">失败数。</param>
/// <param name="Remaining">残留对象数。</param>
/// <param name="Result">结果（Success/Partial/Blocked/SoftDeleted/TrashFailed）。</param>
/// <param name="TrashPath">软删除隔离区路径（物理删除/阻断时为 null）。</param>
internal sealed record DeletionAuditEntry(
    DateTimeOffset Timestamp,
    string Tool,
    string Target,
    bool Recursive,
    string? Reason,
    long TotalBytes,
    int FileCount,
    int DirectoryCount,
    int ReparsePointCount,
    bool IsIncomplete,
    string Fingerprint,
    int DeletedFiles,
    int DeletedDirectories,
    int Failed,
    int Remaining,
    string Result,
    string? TrashPath);

/// <summary>删除审计 JSON 序列化上下文（AOT）。</summary>
[JsonSerializable(typeof(DeletionAuditEntry))]
internal sealed partial class DeletionAuditJsonContext : JsonSerializerContext;
