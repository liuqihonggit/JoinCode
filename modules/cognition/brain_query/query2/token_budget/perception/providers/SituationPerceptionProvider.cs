namespace Core.Query.Perception;

/// <summary>
/// 显式流程感知 provider（DSG075 / ADR 0237）— 读取会话上一环境锚点，探测当前电脑/工具链/项目/Git，
/// 驱动状态机并在换电脑/换目录时通过 MustDeliver 告知 AI；锚点变化时回写 meta.json。
/// </summary>
internal static class SituationPerceptionProvider {
    /// <summary>创建显式流程感知源（开关关闭返回空）。</summary>
    public static async Task<IReadOnlyList<IPerceptionSource>> CreateAsync(
        PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.SituationPerceptionEnabled) return [];
        var cwd = SubAgentContext.GetEffectiveCwd();
        var sessionId = SessionId.From(request.ResolveSessionId(request.QueryContext));
        var transcripts = request.ServiceProvider.GetService<ITranscriptService>();
        var (existingInfo, previous) = await LoadSituationContextAsync(transcripts, sessionId, cancellationToken).ConfigureAwait(false);
        var session = await CollectSituationAsync(cwd, previous, cancellationToken).ConfigureAwait(false);
        await PersistSituationAnchorAsync(transcripts, sessionId, cwd, existingInfo, session, cancellationToken).ConfigureAwait(false);
        IPerceptionSource source = new SituationPerceptionSource(session);
        Diag.WriteLine($"[PERCEPTION-SITUATION] wired intent={session.Intent.State} env={session.EnvironmentState} os={session.OsState} project={session.ProjectState} git={session.GitState} changed={string.Join(',', session.Switch.ChangedAspects)}");
        return [source];
    }

    private static async Task<(SessionInfo? Info, SituationAnchor? Previous)> LoadSituationContextAsync(
        ITranscriptService? transcripts, SessionId? sessionId, CancellationToken cancellationToken) {
        if (transcripts is null || sessionId is not { } sid || sid.IsEmpty) return (null, null);
        SessionInfo? info = null;
        try {
            info = await transcripts.GetSessionInfoAsync(sid, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] read session meta failed: {ex.GetType().Name}: {ex.Message}");
        }
        if (info is null) return (null, null);
        var anchor = new SituationAnchor {
            Host = info.EnvironmentHost,
            WorkingDirectory = info.EnvironmentWorkingDirectory,
            Signature = info.EnvironmentSignature,
        };
        return (info, anchor.IsEmpty ? null : anchor);
    }

    private static async Task<SituationSession> CollectSituationAsync(
        string cwd, SituationAnchor? previous, CancellationToken cancellationToken) {
        try {
            return await SituationSession.CollectAsync(cwd, previous, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] collect exception: {ex.GetType().Name}: {ex.Message}");
            var host = SituationHost.Capture(cwd);
            var failedAnchor = new SituationAnchor { Host = host.HostKey, WorkingDirectory = host.WorkingDirectory };
            return SituationSession.FromProbeResult(new SituationProbeResult {
                Snapshot = new SituationSnapshot { Host = host, DegradedReasons = [$"collect:{ex.GetType().Name}: {ex.Message}"] },
                Switch = new SituationSwitch { Current = failedAnchor },
                Anchor = failedAnchor,
                CollectionError = $"{ex.GetType().Name}: {ex.Message}",
            });
        }
    }

    private static async Task PersistSituationAnchorAsync(
        ITranscriptService? transcripts, SessionId? sessionId, string cwd, SessionInfo? existingInfo,
        SituationSession session, CancellationToken cancellationToken) {
        if (transcripts is null || sessionId is not { } sid || sid.IsEmpty || session.Unavailable) return;
        var anchor = session.Anchor;
        var anchorChanged = existingInfo is null
            || !string.Equals(existingInfo.EnvironmentHost, anchor.Host, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existingInfo.EnvironmentWorkingDirectory, anchor.WorkingDirectory, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existingInfo.EnvironmentSignature, anchor.Signature, StringComparison.OrdinalIgnoreCase);
        if (!anchorChanged) return;
        try {
            var info = existingInfo ?? new SessionInfo {
                Id = sid.Value,
                ProjectPath = cwd,
                ProjectName = Path.GetFileName(cwd),
                CreatedAt = DateTime.UtcNow,
            };
            await transcripts.SaveSessionInfoAsync(sid, info with {
                EnvironmentHost = anchor.Host,
                EnvironmentWorkingDirectory = anchor.WorkingDirectory,
                EnvironmentSignature = anchor.Signature,
            }, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] save anchor failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}