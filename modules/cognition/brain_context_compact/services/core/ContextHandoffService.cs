namespace Core.Context.Compact;

/// <summary>
/// 上下文交接服务（DSG082）— 编排交接文档写入、档案存档、窗口切换与台账登记；
/// 模式在构造期快照（一臂一进程），任何失败一律 fail-safe 回退 Legacy。
/// </summary>
public sealed partial class ContextHandoffService : ServiceEntity, IContextHandoffService {
    private readonly IContextHandoffCheckpointWriter _checkpointWriter;
    private readonly IContextHandoffWindowSwitcher? _windowSwitcher;
    private readonly IContextHandoffArchiveIndexer? _archiveIndexer;
    private readonly IChatService? _chatService;
    private readonly ContextHandoffLedger _ledger;
    private readonly ContextHandoffOptions _options;
    private readonly CompactRunId _runId;
    private readonly ILogger<ContextHandoffService>? _logger;

    /// <inheritdoc />
    ContextHandoffMode IContextHandoffService.Mode => JccContextHandoffMode.Mode;

    /// <summary>
    /// 初始化 <see cref="ContextHandoffService"/> 实例。
    /// </summary>
    /// <param name="checkpointWriter">交接文档写入器。</param>
    /// <param name="fileSystem">文件系统抽象（台账与交接文档落盘）。</param>
    /// <param name="options">交接配置快照；null 时在构造期从参数目录读取。</param>
    /// <param name="windowSwitcher">窗口切换计划器（正式切窗必需；缺失时回退 Legacy）。</param>
    /// <param name="archiveIndexer">档案索引器（正式切窗必需；缺失时回退 Legacy）。</param>
    /// <param name="chatService">聊天服务（正式切窗时安装替换历史；缺失时回退 Legacy）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ContextHandoffService(
        IContextHandoffCheckpointWriter checkpointWriter,
        IFileSystem fileSystem,
        ContextHandoffOptions? options = null,
        IContextHandoffWindowSwitcher? windowSwitcher = null,
        IContextHandoffArchiveIndexer? archiveIndexer = null,
        IChatService? chatService = null,
        ILogger<ContextHandoffService>? logger = null) {
        _checkpointWriter = checkpointWriter ?? throw new ArgumentNullException(nameof(checkpointWriter));
        ArgumentNullException.ThrowIfNull(fileSystem);
        _options = options ?? ContextHandoffOptions.FromCatalog();
        _windowSwitcher = windowSwitcher;
        _archiveIndexer = archiveIndexer;
        _chatService = chatService;
        _runId = CompactRunId.From($"{DateTime.UtcNow:yyyyMMddHHmmss}-{Environment.ProcessId}");
        _ledger = new ContextHandoffLedger(fileSystem);
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ContextHandoffOutcome> ExecuteAsync(
        ContextHandoffRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);

        var stateMachine = new ContextHandoffStateMachine();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var handoffId = HandoffId.From(Guid.NewGuid().ToString("N")[..12]);

        var mode = JccContextHandoffMode.Mode;
        if (mode == ContextHandoffMode.Legacy) {
            return new ContextHandoffOutcome {
                State = ContextHandoffState.Legacy,
                FallbackToLegacy = true,
                FallbackReason = "legacy",
            };
        }

        if (mode == ContextHandoffMode.Shadow) {
            return await ExecuteShadowAsync(request, stateMachine, handoffId, sw, cancellationToken).ConfigureAwait(false);
        }

        return await ExecuteHandoffAsync(request, stateMachine, handoffId, sw, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ContextHandoffOutcome> ExecuteShadowAsync(
        ContextHandoffRequest request,
        ContextHandoffStateMachine stateMachine,
        HandoffId handoffId,
        System.Diagnostics.Stopwatch sw,
        CancellationToken cancellationToken) {
        var checkpoint = await _checkpointWriter.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        if (checkpoint.Document is not null) {
            await _ledger.SaveDocumentAsync(request.SessionId, checkpoint.Document, cancellationToken).ConfigureAwait(false);
        }

        if (checkpoint.Success) {
            stateMachine.TryTransitionTo(ContextHandoffState.ShadowRecorded);
        }

        sw.Stop();
        await AppendLedgerAsync(
            request, checkpoint.CheckpointTokens, checkpoint.FieldsComplete, ArchiveId.Empty,
            checkpoint.Success ? "shadow_recorded" : "shadow_failed",
            checkpoint.FailureReason ?? string.Empty, sw.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);

        Diag.WriteLine(
            $"[CTX-HANDOFF] shadow={(checkpoint.Success ? "recorded" : "failed")} handoffId={handoffId} " +
            $"fields={checkpoint.FieldsComplete}/{ContextHandoffCheckpointResult.FieldsTotal} tokens={checkpoint.CheckpointTokens} " +
            $"reason={checkpoint.FailureReason ?? "-"}");
        if (!checkpoint.Success) {
            _logger?.LogWarning("[CTX-HANDOFF] 影子交接文档校验失败，行为不变继续 Legacy: {Reason}", checkpoint.FailureReason);
        }

        return new ContextHandoffOutcome {
            State = stateMachine.CurrentState,
            FallbackToLegacy = true,
            HandoffId = handoffId,
            CheckpointTokens = checkpoint.CheckpointTokens,
            FieldsComplete = checkpoint.FieldsComplete,
            CheckpointDocument = checkpoint.Document,
            FallbackReason = checkpoint.FailureReason,
        };
    }

    private async Task<ContextHandoffOutcome> ExecuteHandoffAsync(
        ContextHandoffRequest request,
        ContextHandoffStateMachine stateMachine,
        HandoffId handoffId,
        System.Diagnostics.Stopwatch sw,
        CancellationToken cancellationToken) {
        stateMachine.TryTransitionTo(ContextHandoffState.HandoffWriting);
        var checkpoint = await _checkpointWriter.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!checkpoint.Success || checkpoint.Document is null) {
            return await FallbackAsync(stateMachine, request, handoffId, sw, checkpoint,
                checkpoint.FailureReason ?? "checkpoint_failed", cancellationToken).ConfigureAwait(false);
        }
        if (_windowSwitcher is null || _archiveIndexer is null || _chatService is null) {
            return await FallbackAsync(stateMachine, request, handoffId, sw, checkpoint,
                "switch_dependencies_missing", cancellationToken).ConfigureAwait(false);
        }

        var plan = _windowSwitcher.BuildPlan(request.Messages, checkpoint.Document);
        if (plan.ArchivedMessages.Count == 0) {
            return await FallbackAsync(stateMachine, request, handoffId, sw, checkpoint,
                "nothing_to_archive", cancellationToken).ConfigureAwait(false);
        }

        var archiveId = await TryArchiveAsync(request, plan, checkpoint.Document, cancellationToken).ConfigureAwait(false);
        if ((archiveId ?? default).IsEmpty) {
            return await FallbackAsync(stateMachine, request, handoffId, sw, checkpoint,
                "archive_failed", cancellationToken).ConfigureAwait(false);
        }
        var switchError = await TrySwitchWindowAsync(checkpoint.Document, plan, cancellationToken).ConfigureAwait(false);
        if (switchError is not null) {
            return await FallbackAsync(stateMachine, request, handoffId, sw, checkpoint,
                $"switch_failed: {switchError}", cancellationToken).ConfigureAwait(false);
        }
        return await CompleteHandoffAsync(stateMachine, request, handoffId, sw, checkpoint, archiveId.GetValueOrDefault(), plan, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ArchiveId?> TryArchiveAsync(
        ContextHandoffRequest request,
        ContextHandoffWindowPlan plan,
        string handoffDocument,
        CancellationToken cancellationToken) {
        if (_archiveIndexer is null) return null;
        try {
            return await _archiveIndexer.ArchiveAsync(
                request.SessionId, plan.ArchivedMessages, handoffDocument, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            return null;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[CTX-HANDOFF] 旧消息存档异常，回退 Legacy");
            return null;
        }
    }

    private async Task<string?> TrySwitchWindowAsync(
        string handoffDocument, ContextHandoffWindowPlan plan, CancellationToken cancellationToken) {
        if (_chatService is null) return "missing_chat_service";
        try {
            await _chatService.SwitchHandoffWindowAsync(handoffDocument, plan.PreservedMessages, cancellationToken).ConfigureAwait(false);
            return null;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[CTX-HANDOFF] 安装替换历史失败，回退 Legacy");
            return ex.GetType().Name;
        }
    }

    private async Task<ContextHandoffOutcome> CompleteHandoffAsync(
        ContextHandoffStateMachine stateMachine,
        ContextHandoffRequest request,
        HandoffId handoffId,
        System.Diagnostics.Stopwatch sw,
        ContextHandoffCheckpointResult checkpoint,
        ArchiveId archiveId,
        ContextHandoffWindowPlan plan,
        CancellationToken cancellationToken) {
        stateMachine.TryTransitionTo(ContextHandoffState.WindowSwitched);
        var finalState = JccContextHandoffMode.Mode == ContextHandoffMode.Handoff
            ? ContextHandoffState.ActiveWithArchive
            : ContextHandoffState.ActiveNoArchive;
        stateMachine.TryTransitionTo(finalState);

        sw.Stop();
        await AppendLedgerAsync(
            request, checkpoint.CheckpointTokens, checkpoint.FieldsComplete, archiveId,
            "window_switched", string.Empty, sw.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
        Diag.WriteLine(
            $"[CTX-HANDOFF] window_switched handoffId={handoffId} archiveId={archiveId} removed={plan.ArchivedMessages.Count} " +
            $"preserved={plan.PreservedMessages.Count} postTokens={plan.PostCompactTokens} state={finalState}");

        return new ContextHandoffOutcome {
            State = finalState,
            FallbackToLegacy = false,
            WindowSwitched = true,
            HandoffId = handoffId,
            ArchiveId = archiveId,
            CheckpointTokens = checkpoint.CheckpointTokens,
            FieldsComplete = checkpoint.FieldsComplete,
            CheckpointDocument = checkpoint.Document,
            PostCompactTokens = plan.PostCompactTokens,
            MessagesRemoved = plan.ArchivedMessages.Count,
            MessagesPreserved = plan.PreservedMessages.Count,
        };
    }

    private async Task<ContextHandoffOutcome> FallbackAsync(
        ContextHandoffStateMachine stateMachine,
        ContextHandoffRequest request,
        HandoffId handoffId,
        System.Diagnostics.Stopwatch sw,
        ContextHandoffCheckpointResult checkpoint,
        string reason,
        CancellationToken cancellationToken) {
        stateMachine.TryTransitionTo(ContextHandoffState.LegacyCompacted);
        if (checkpoint.Document is not null) {
            await _ledger.SaveDocumentAsync(request.SessionId, checkpoint.Document, cancellationToken).ConfigureAwait(false);
        }
        sw.Stop();
        await AppendLedgerAsync(
            request, checkpoint.CheckpointTokens, checkpoint.FieldsComplete, ArchiveId.Empty,
            "fallback_legacy", reason, sw.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
        Diag.WriteLine(
            $"[CTX-HANDOFF] fallback_legacy handoffId={handoffId} fields={checkpoint.FieldsComplete}/{ContextHandoffCheckpointResult.FieldsTotal} " +
            $"tokens={checkpoint.CheckpointTokens} reason={reason}");
        _logger?.LogWarning("[CTX-HANDOFF] 正式交接失败，回退 Legacy: {Reason}", reason);
        return new ContextHandoffOutcome {
            State = ContextHandoffState.LegacyCompacted,
            FallbackToLegacy = true,
            HandoffId = handoffId,
            CheckpointTokens = checkpoint.CheckpointTokens,
            FieldsComplete = checkpoint.FieldsComplete,
            FallbackReason = reason,
        };
    }

    private Task AppendLedgerAsync(
        ContextHandoffRequest request,
        int checkpointTokens,
        int fieldsComplete,
        ArchiveId archiveId,
        string switchResult,
        string fallbackReason,
        long elapsedMs,
        CancellationToken cancellationToken) =>
        _ledger.AppendAsync(new ContextHandoffLedgerEntry {
            RunId = _runId,
            Arm = ArmOf(JccContextHandoffMode.Mode),
            SessionId = request.SessionId,
            Mode = ModeWire(JccContextHandoffMode.Mode),
            TriggerTokens = request.TriggerTokens,
            CheckpointTokens = checkpointTokens,
            CheckpointFieldsComplete = fieldsComplete,
            ArchiveId = archiveId,
            SwitchResult = switchResult,
            FallbackReason = fallbackReason,
            ElapsedMs = elapsedMs,
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
        }, cancellationToken);

    private static string ArmOf(ContextHandoffMode mode) => mode switch {
        ContextHandoffMode.Legacy => "A",
        ContextHandoffMode.Handoff => "B",
        ContextHandoffMode.Shadow => "C",
        ContextHandoffMode.HandoffNoArchive => "D",
        _ => "?",
    };

    private static string ModeWire(ContextHandoffMode mode) => mode switch {
        ContextHandoffMode.Legacy => "legacy",
        ContextHandoffMode.Shadow => "shadow",
        ContextHandoffMode.Handoff => "handoff",
        ContextHandoffMode.HandoffNoArchive => "handoff_no_archive",
        _ => "unknown",
    };
}
