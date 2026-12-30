namespace Core.Query.Perception;

/// <summary>
/// 感知独立进程提供者 — 开关开启时装配 <see cref="DaemonPerceptionSource"/>，首次装配触发自动拉起；
/// 关闭时返回空列表（不启动进程、不注入句柄/事件）。
/// </summary>
internal static class DaemonPerceptionProvider {
    /// <summary>构建 daemon 源。</summary>
    /// <param name="request">感知请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>感知源列表。</returns>
    public static async Task<IReadOnlyList<IPerceptionSource>> CreateAsync(
        PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.PerceptionDaemonEnabled) {
            Diag.WriteLine("[PERCEPTION] daemon provider skipped (PerceptionDaemon disabled)");
            return [];
        }

        var endpoint = await PerceptionDaemonLauncher.EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
        var sessionId = request.ResolveSessionId(request.QueryContext) ?? "default";
        Diag.WriteLine($"[PERCEPTION] daemon wired endpoint={endpoint.BaseUrl ?? "none"} available={endpoint.Available} detail={endpoint.Detail} session={sessionId}");
        return [new DaemonPerceptionSource(endpoint.BaseUrl, endpoint.Available, SessionId.From(sessionId))];
    }
}
