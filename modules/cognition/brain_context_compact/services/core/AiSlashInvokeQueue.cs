namespace Core.Context.Compact;

/// <summary>AI 主动斜杠命令台账 DTO（DSG084）。</summary>
internal sealed class AiSlashLedgerEntry {
    /// <summary>本次进程运行标识。</summary>
    public CompactRunId RunId { get; set; } = CompactRunId.Empty;
    /// <summary>模式臂标识。</summary>
    public string Arm { get; set; } = string.Empty;
    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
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
internal sealed partial class AiSlashLedgerJsonContext : JsonSerializerContext;

/// <summary>跨进程待执行请求（DSG084 / ADR 0266）：子进程 <c>jcc tool call slash_call</c> 写入，活会话回合末读取。</summary>
internal sealed class AiSlashPendingEntry {
    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
    /// <summary>规范化命令名。</summary>
    public string Command { get; set; } = string.Empty;
    /// <summary>命令参数原文。</summary>
    public string Arguments { get; set; } = string.Empty;
    /// <summary>入队时的实验臂标识。</summary>
    public string Arm { get; set; } = string.Empty;
    /// <summary>入队时间（UTC ISO-8601）。</summary>
    public string Timestamp { get; set; } = string.Empty;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AiSlashLedgerEntry))]
[JsonSerializable(typeof(AiSlashPendingEntry))]
internal sealed partial class AiSlashLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// AI 主动斜杠命令队列（DSG084）— 按会话隔离的 FIFO 待执行队列 + JSONL 台账
/// <c>{cwd}/.xxx/logs/ai-slash/ledger.jsonl</c>；写台账失败只告警不阻断。
/// 待执行项落盘到 <c>{cwd}/.xxx/logs/ai-slash/pending/&lt;session&gt;/</c>，使子进程
/// <c>jcc tool call slash_call</c> 也能把请求投递给活会话，回合末由 <see cref="DrainAsync"/> 消费。
/// </summary>
public sealed partial class AiSlashInvokeQueue : ServiceEntity, IAiSlashInvokeQueue {
    /// <summary>待执行项最长保留期限 — 超过即视为孤儿会话遗留，由后续入队或回合末 Drain 清扫（参数 <c>AiSlashPending.TtlMs</c>）。</summary>
    public static TimeSpan StalePendingAge => FeatureFlagCatalog.GetTimeSpan("AiSlashPending.TtlMs");

    private readonly IFileSystem _fileSystem;
    private readonly ILogger<AiSlashInvokeQueue>? _logger;
    private readonly string _ledgerDirectory;
    private readonly CompactRunId _runId;
    private static long s_pendingSequence;

    /// <summary>初始化 AI 主动斜杠队列服务。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="logger">可选日志记录器。</param>
    /// <param name="rootDirectory">队列根目录（缺省为进程当前目录；子进程 CLI 传宿主注入的工作根）。</param>
    public AiSlashInvokeQueue(IFileSystem fileSystem, ILogger<AiSlashInvokeQueue>? logger = null, string? rootDirectory = null) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _logger = logger;
        var root = string.IsNullOrWhiteSpace(rootDirectory) ? _fileSystem.GetCurrentDirectory() : rootDirectory;
        _ledgerDirectory = Path.Combine(root, ".xxx", "logs", "ai-slash");
        _runId = CompactRunId.From($"{DateTime.UtcNow:yyyyMMddHHmmss}-{Environment.ProcessId}");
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
        CleanupStalePending(DateTime.UtcNow);
        await WritePendingAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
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
    public async Task<IReadOnlyList<AiSlashInvokeRequest>> DrainAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        CleanupStalePending(DateTime.UtcNow);
        var directory = PendingDirectory(sessionId);
        if (!_fileSystem.DirectoryExists(directory)) return [];
        string[] files;
        try {
            files = _fileSystem.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AI-SLASH] 读取待执行目录失败（不阻断）");
            return [];
        }
        Array.Sort(files, StringComparer.Ordinal);
        var drained = new List<AiSlashInvokeRequest>(files.Length);
        foreach (var file in files) {
            try {
                var json = await _fileSystem.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                var entry = JsonSerializer.Deserialize(json, AiSlashLedgerJsonContext.Default.AiSlashPendingEntry);
                if (entry is not null && string.Equals(entry.SessionId.Value, sessionId.Value, StringComparison.Ordinal)) {
                    drained.Add(new AiSlashInvokeRequest {
                        SessionId = sessionId,
                        Command = entry.Command,
                        Arguments = entry.Arguments,
                        Arm = entry.Arm,
                        Timestamp = DateTimeOffset.TryParse(entry.Timestamp, System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.RoundtripKind, out var parsed) ? parsed : DateTimeOffset.UtcNow,
                    });
                }
                _fileSystem.DeleteFile(file);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[AI-SLASH] 读取待执行项失败（跳过）: {File}", Path.GetFileName(file));
            }
        }
        if (drained.Count > 0)
            Diag.WriteLine($"[AI-SLASH] drain count={drained.Count} session={sessionId.Value}");
        return drained;
    }

    /// <summary>清扫超过 <see cref="StalePendingAge"/> 的遗留待执行项与中断写入的临时文件。</summary>
    /// <param name="utcNow">当前 UTC 时间（测试可注入）。</param>
    /// <returns>清理的文件数。</returns>
    internal int CleanupStalePending(DateTime utcNow) {
        var pendingRoot = Path.Combine(_ledgerDirectory, "pending");
        if (!_fileSystem.DirectoryExists(pendingRoot)) return 0;
        var cutoff = utcNow - StalePendingAge;
        var removed = 0;
        string[] directories;
        try {
            directories = _fileSystem.GetDirectories(pendingRoot, "*", SearchOption.TopDirectoryOnly);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AI-SLASH] 扫描待执行目录失败（不阻断）");
            return 0;
        }
        foreach (var directory in directories) {
            string[] files;
            try {
                files = _fileSystem.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
                if (files.Length > 0) {
                    var temp = _fileSystem.GetFiles(directory, "*.tmp", SearchOption.TopDirectoryOnly);
                    if (temp.Length > 0) files = [.. files, .. temp];
                }
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[AI-SLASH] 扫描待执行会话目录失败（跳过）");
                continue;
            }
            foreach (var file in files) {
                try {
                    if (_fileSystem.GetLastWriteTimeUtc(file) < cutoff) {
                        _fileSystem.DeleteFile(file);
                        removed++;
                    }
                } catch (Exception ex) {
                    _logger?.LogWarning(ex, "[AI-SLASH] 清理过期待执行项失败（跳过）: {File}", Path.GetFileName(file));
                }
            }
        }
        if (removed > 0)
            Diag.WriteLine($"[AI-SLASH] cleanup_stale removed={removed} cutoff={cutoff:O}");
        return removed;
    }

    private string PendingDirectory(SessionId sessionId) {
        var safe = new StringBuilder(sessionId.Value.Length);
        foreach (var ch in sessionId.Value)
            safe.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        return Path.Combine(_ledgerDirectory, "pending", safe.ToString());
    }

    private async Task WritePendingAsync(SessionId sessionId, AiSlashInvokeRequest request, CancellationToken cancellationToken) {
        try {
            var directory = PendingDirectory(sessionId);
            _fileSystem.CreateDirectory(directory);
            var seq = Interlocked.Increment(ref s_pendingSequence);
            var fileName = $"{request.Timestamp.UtcDateTime.Ticks:D19}-{seq:D10}-{Guid.NewGuid():N}.json";
            var entry = new AiSlashPendingEntry {
                SessionId = sessionId,
                Command = request.Command,
                Arguments = request.Arguments,
                Arm = request.Arm,
                Timestamp = request.Timestamp.ToString("O"),
            };
            var json = JsonSerializer.Serialize(entry, AiSlashLedgerJsonContext.Default.AiSlashPendingEntry);
            var finalPath = Path.Combine(directory, fileName);
            var tempPath = finalPath + ".tmp";
            await _fileSystem.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
            _fileSystem.MoveFile(tempPath, finalPath, overwrite: false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AI-SLASH] 待执行项落盘失败（不阻断）");
            Diag.WriteLine($"[AI-SLASH] pending_write_failed: {ex.GetType().Name}: {ex.Message}");
        }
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
                SessionId = sessionId,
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
