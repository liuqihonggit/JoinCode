namespace Core.Context.Compact;

/// <summary>AI 主动斜杠命令台账 DTO（DSG084）。</summary>
internal sealed class AiSlashLedgerEntry {
    /// <summary>本次进程运行标识。</summary>
    public string RunId { get; set; } = string.Empty;
    /// <summary>模式臂标识。</summary>
    public string Arm { get; set; } = string.Empty;
    /// <summary>会话标识。</summary>
    public string SessionId { get; set; } = string.Empty;
    /// <summary>规范化命令名。</summary>
    public string Command { get; set; } = string.Empty;
    /// <summary>命令参数原文。</summary>
    public string Arguments { get; set; } = string.Empty;
    /// <summary>状态机状态（queued/shadow_recorded/completed/fallback_legacy/rejected）。</summary>
    public string State { get; set; } = string.Empty;
    /// <summary>拒绝或失败原因。</summary>
    public string Reason { get; set; } = string.Empty;
    /// <summary>从入队到结果的耗时（毫秒）。</summary>
    public long ElapsedMs { get; set; }
    /// <summary>记录时间（UTC ISO-8601）。</summary>
    public string Timestamp { get; set; } = string.Empty;
}

/// <summary>AI 主动斜杠命令台账 NativeAOT JSON 上下文（DSG084）。</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AiSlashLedgerEntry))]
internal sealed partial class AiSlashLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// AI 主动斜杠命令队列（DSG084）— 按会话隔离的 FIFO 待执行队列 + JSONL 台账
/// <c>{cwd}/.xxx/logs/ai-slash/ledger.jsonl</c>；写台账失败只告警不阻断。
/// </summary>
public sealed partial class AiSlashInvokeQueue : ServiceEntity, IAiSlashInvokeQueue {
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<AiSlashInvokeQueue>? _logger;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<AiSlashInvokeRequest>> _pending = new(StringComparer.Ordinal);
    private readonly string _ledgerDirectory;
    private readonly string _runId;

    /// <summary>初始化 AI 主动斜杠队列服务。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="logger">可选日志记录器。</param>
    public AiSlashInvokeQueue(IFileSystem fileSystem, ILogger<AiSlashInvokeQueue>? logger = null) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _logger = logger;
        _ledgerDirectory = Path.Combine(_fileSystem.GetCurrentDirectory(), ".xxx", "logs", "ai-slash");
        _runId = $"{DateTime.UtcNow:yyyyMMddHHmmss}-{Environment.ProcessId}";
    }

    /// <inheritdoc />
    public async Task<AiSlashEnqueueResult> EnqueueAsync(
        SessionId sessionId,
        string command,
        string? arguments,
        CancellationToken cancellationToken = default) {
        var normalized = AiSlashAllowlist.Normalize(command);
        var args = (arguments ?? string.Empty).Trim();
        var machine = new AiSlashInvokeStateMachine();
        var arm = JccAiContextMapMode.MapFoldMode.ToString();

        if (!JccAiContextMapMode.AiSlashEnabled) {
            machine.TryTransitionTo(AiSlashInvokeState.Rejected);
            await WriteLedgerAsync(sessionId, normalized, args, machine.CurrentState, "disabled", 0, arm, cancellationToken).ConfigureAwait(false);
            return Reject(machine.CurrentState, "AI 主动斜杠总开关未开启");
        }
        if (normalized.Length == 0 || !AiSlashAllowlist.IsAllowed(normalized)) {
            machine.TryTransitionTo(AiSlashInvokeState.Rejected);
            await WriteLedgerAsync(sessionId, normalized, args, machine.CurrentState, "not_allowlisted", 0, arm, cancellationToken).ConfigureAwait(false);
            return Reject(machine.CurrentState, "命令不在 AI 斜杠白名单（fail-closed）");
        }
        if (normalized == "compact" && !JccAiContextMapMode.AiSlashCompactAllowed) {
            machine.TryTransitionTo(AiSlashInvokeState.Rejected);
            await WriteLedgerAsync(sessionId, normalized, args, machine.CurrentState, "compact_disabled", 0, arm, cancellationToken).ConfigureAwait(false);
            return Reject(machine.CurrentState, "AiSlashInvokeCompact 已关闭，拒绝 compact");
        }

        if (JccAiContextMapMode.AiSlashShadow) {
            machine.TryTransitionTo(AiSlashInvokeState.ShadowRecorded);
            await WriteLedgerAsync(sessionId, normalized, args, machine.CurrentState, string.Empty, 0, arm, cancellationToken).ConfigureAwait(false);
            Diag.WriteLine($"[AI-SLASH] enqueue command={normalized} state={machine.CurrentState} shadow=True arm={arm} session={sessionId.Value}");
            return new AiSlashEnqueueResult {
                Accepted = true,
                Shadowed = true,
                State = machine.CurrentState.ToString(),
                Message = "shadow_recorded: 调用意图已登记，影子模式不执行命令",
            };
        }

        machine.TryTransitionTo(AiSlashInvokeState.Queued);
        var request = new AiSlashInvokeRequest {
            SessionId = sessionId,
            Command = normalized,
            Arguments = args,
            Arm = arm,
            Timestamp = DateTimeOffset.UtcNow,
        };
        var queue = _pending.GetOrAdd(sessionId.Value, static _ => new ConcurrentQueue<AiSlashInvokeRequest>());
        queue.Enqueue(request);
        await WriteLedgerAsync(sessionId, normalized, args, machine.CurrentState, string.Empty, 0, arm, cancellationToken).ConfigureAwait(false);
        Diag.WriteLine($"[AI-SLASH] enqueue command={normalized} state={machine.CurrentState} shadow=False arm={arm} session={sessionId.Value}");
        return new AiSlashEnqueueResult {
            Accepted = true,
            Queued = true,
            State = machine.CurrentState.ToString(),
            Message = "queued: 请求已排队，将在本回合结束后由当前会话执行",
        };
    }

    /// <inheritdoc />
    public IReadOnlyList<AiSlashInvokeRequest> Drain(SessionId sessionId) {
        if (!_pending.TryGetValue(sessionId.Value, out var queue)) return [];
        var drained = new List<AiSlashInvokeRequest>();
        while (queue.TryDequeue(out var item)) drained.Add(item);
        if (queue.IsEmpty) _pending.TryRemove(sessionId.Value, out _);
        if (drained.Count > 0)
            Diag.WriteLine($"[AI-SLASH] drain count={drained.Count} session={sessionId.Value}");
        return drained;
    }

    /// <inheritdoc />
    public async Task RecordOutcomeAsync(
        SessionId sessionId,
        AiSlashInvokeRequest request,
        bool success,
        string? reason = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        var machine = new AiSlashInvokeStateMachine();
        machine.TryTransitionTo(AiSlashInvokeState.Queued);
        machine.TryTransitionTo(AiSlashInvokeState.Executing);
        machine.TryTransitionTo(success ? AiSlashInvokeState.Completed : AiSlashInvokeState.FallbackLegacy);
        var elapsed = Math.Max(0, (long)(DateTimeOffset.UtcNow - request.Timestamp).TotalMilliseconds);
        await WriteLedgerAsync(sessionId, request.Command, request.Arguments, machine.CurrentState,
            success ? string.Empty : reason ?? "failed", elapsed, request.Arm, cancellationToken).ConfigureAwait(false);
        Diag.WriteLine($"[AI-SLASH] outcome command={request.Command} state={machine.CurrentState} reason={(success ? "-" : reason ?? "failed")} session={sessionId.Value}");
    }

    private static AiSlashEnqueueResult Reject(AiSlashInvokeState state, string message) {
        Diag.WriteLine($"[AI-SLASH] rejected state={state} reason={message}");
        return new AiSlashEnqueueResult {
            Accepted = false,
            State = state.ToString(),
            Message = message,
        };
    }

    private async Task WriteLedgerAsync(
        SessionId sessionId,
        string command,
        string arguments,
        AiSlashInvokeState state,
        string reason,
        long elapsedMs,
        string arm,
        CancellationToken cancellationToken) {
        try {
            _fileSystem.CreateDirectory(_ledgerDirectory);
            var entry = new AiSlashLedgerEntry {
                RunId = _runId,
                Arm = arm,
                SessionId = sessionId.Value,
                Command = command,
                Arguments = arguments,
                State = state.ToString().ToLowerInvariant(),
                Reason = reason,
                ElapsedMs = elapsedMs,
                Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            };
            var json = JsonSerializer.Serialize(entry, AiSlashLedgerJsonContext.Default.AiSlashLedgerEntry);
            await _fileSystem.AppendAllTextAsync(Path.Combine(_ledgerDirectory, "ledger.jsonl"), json + Environment.NewLine, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AI-SLASH] 台账写入失败（不阻断）");
            Diag.WriteLine($"[AI-SLASH] ledger_write_failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
