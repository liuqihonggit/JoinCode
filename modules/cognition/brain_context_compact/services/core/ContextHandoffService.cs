namespace Core.Context.Compact;

/// <summary>
/// 上下文交接服务（DSG082）— 编排交接文档写入、台账登记与失败回退；模式在构造期快照（一臂一进程）。
/// </summary>
public sealed partial class ContextHandoffService : ServiceEntity, IContextHandoffService {
    private readonly IContextHandoffCheckpointWriter _checkpointWriter;
    private readonly ContextHandoffLedger _ledger;
    private readonly ContextHandoffOptions _options;
    private readonly ContextHandoffMode _mode;
    private readonly string _runId;
    private readonly ILogger<ContextHandoffService>? _logger;

    /// <summary>
    /// 初始化 <see cref="ContextHandoffService"/> 实例。
    /// </summary>
    /// <param name="checkpointWriter">交接文档写入器。</param>
    /// <param name="fileSystem">文件系统抽象（台账与交接文档落盘）。</param>
    /// <param name="options">交接配置快照；null 时在构造期从参数目录读取。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ContextHandoffService(
        IContextHandoffCheckpointWriter checkpointWriter,
        IFileSystem fileSystem,
        ContextHandoffOptions? options = null,
        ILogger<ContextHandoffService>? logger = null) {
        _checkpointWriter = checkpointWriter ?? throw new ArgumentNullException(nameof(checkpointWriter));
        ArgumentNullException.ThrowIfNull(fileSystem);
        _options = options ?? ContextHandoffOptions.FromCatalog();
        _mode = JccContextHandoffMode.Mode;
        _runId = $"{DateTime.UtcNow:yyyyMMddHHmmss}-{Environment.ProcessId}";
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
        var handoffId = Guid.NewGuid().ToString("N")[..12];

        if (_mode == ContextHandoffMode.Legacy) {
            return new ContextHandoffOutcome {
                State = ContextHandoffState.Legacy,
                FallbackToLegacy = true,
                FallbackReason = "legacy",
            };
        }

        if (_mode == ContextHandoffMode.Shadow) {
            return await ExecuteShadowAsync(request, stateMachine, handoffId, sw, cancellationToken).ConfigureAwait(false);
        }

        // P1 批次仅交付影子模式；正式切窗在 P2 接入前一律 fail-safe 回退 Legacy，不改变历史。
        sw.Stop();
        await _ledger.AppendAsync(new ContextHandoffLedgerEntry {
            RunId = _runId,
            Arm = ArmOf(_mode),
            SessionId = request.SessionId.Value,
            Mode = ModeWire(_mode),
            TriggerTokens = request.TriggerTokens,
            CheckpointTokens = 0,
            CheckpointFieldsComplete = 0,
            ArchiveId = string.Empty,
            SwitchResult = "fallback_legacy",
            FallbackReason = "switch_pending",
            ElapsedMs = sw.ElapsedMilliseconds,
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
        }, cancellationToken).ConfigureAwait(false);
        stateMachine.TryTransitionTo(ContextHandoffState.LegacyCompacted);
        return new ContextHandoffOutcome {
            State = ContextHandoffState.LegacyCompacted,
            FallbackToLegacy = true,
            HandoffId = handoffId,
            FallbackReason = "switch_pending",
        };
    }

    private async Task<ContextHandoffOutcome> ExecuteShadowAsync(
        ContextHandoffRequest request,
        ContextHandoffStateMachine stateMachine,
        string handoffId,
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
        await _ledger.AppendAsync(new ContextHandoffLedgerEntry {
            RunId = _runId,
            Arm = ArmOf(_mode),
            SessionId = request.SessionId.Value,
            Mode = ModeWire(_mode),
            TriggerTokens = request.TriggerTokens,
            CheckpointTokens = checkpoint.CheckpointTokens,
            CheckpointFieldsComplete = checkpoint.FieldsComplete,
            ArchiveId = string.Empty,
            SwitchResult = checkpoint.Success ? "shadow_recorded" : "shadow_failed",
            FallbackReason = checkpoint.FailureReason ?? string.Empty,
            ElapsedMs = sw.ElapsedMilliseconds,
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
        }, cancellationToken).ConfigureAwait(false);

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
            FallbackReason = checkpoint.FailureReason,
        };
    }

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
