namespace Core.Query.Perception;

/// <summary>
/// 感知运行时契约（DSG078）— QueryEngine 与感知系统之间的唯一入口；
/// 负责采集、渲染、决策与执行观察，不暴露内部 source 装配细节。
/// </summary>
public interface IPerceptionRuntime {
    /// <summary>是否存在尚未送达的必达事件。</summary>
    bool HasPendingMustDeliver { get; }

    /// <summary>收尾前通知各源把未到期事件转为必达。</summary>
    void FlushForEnd();

    /// <summary>把一轮模型输出交给感知系统解析决策行。</summary>
    /// <param name="content">模型原始输出。</param>
    void ObserveModelOutput(string? content);

    /// <summary>观察工具调用开始。</summary>
    /// <param name="toolName">工具名。</param>
    void ObserveToolCallStarted(string toolName);

    /// <summary>观察工具调用完成。</summary>
    /// <param name="toolName">工具名。</param>
    /// <param name="succeeded">是否成功。</param>
    void ObserveToolCallCompleted(string toolName, bool succeeded);

    /// <summary>观察到最终直接回复（无工具调用）。</summary>
    void ObserveDirectResponse();

    /// <summary>收集一轮快照。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>感知快照。</returns>
    Task<PerceptionSnapshot> CollectAsync(CancellationToken cancellationToken = default);

    /// <summary>渲染并记账一轮快照。</summary>
    /// <param name="snapshot">快照。</param>
    /// <param name="mustDeliverOnly">是否只渲染必达事件。</param>
    /// <returns>注入文本；无内容为空串。</returns>
    string Consume(PerceptionSnapshot snapshot, bool mustDeliverOnly = false);
}

/// <summary>感知运行时会话请求（DSG078）— 工厂装配 provider 所需的查询期依赖。</summary>
public sealed record PerceptionRuntimeRequest {
    /// <summary>查询上下文。</summary>
    public required QueryMiddlewareContext QueryContext { get; init; }

    /// <summary>宿主服务容器。</summary>
    public required IServiceProvider ServiceProvider { get; init; }

    /// <summary>解析当前查询所属会话 ID。</summary>
    public required Func<QueryMiddlewareContext, string?> ResolveSessionId { get; init; }

    /// <summary>第 0 轮后台安装回调（由 QueryEngine 托管任务宿主提供）。</summary>
    public required Func<IReadOnlyList<EnvironmentFact>, string, RuntimeRoundZeroConfig, QueryMiddlewareContext, IReadOnlyList<EnvironmentFact>> StartBackgroundInstalls { get; init; }

    /// <summary>看门狗自动恢复执行器创建回调（由 QueryEngine 提供唤醒通道）。</summary>
    public required Func<IToolTaskHost, ToolTaskRecoveryExecutor?> CreateWatchdogRecovery { get; init; }
}

/// <summary>感知运行时工厂契约（DSG078）— 唯一创建入口。</summary>
public interface IPerceptionRuntimeFactory {
    /// <summary>按配置目录创建一个查询级感知运行时；总开关关闭或无可用源时返回 null。</summary>
    /// <param name="request">查询期依赖。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IPerceptionRuntime?> CreateAsync(PerceptionRuntimeRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// 感知运行时工厂（DSG078）— 唯一装配入口：读取内嵌 provider 目录 → 过滤开关 → 按 order 排序 →
/// LINQ 链式并行构建 provider → 交给 PerceptionSession。QueryEngine 不再直接 new 任何感知源。
/// </summary>
internal sealed class PerceptionRuntimeFactory : IPerceptionRuntimeFactory {
    private static readonly FrozenDictionary<string, Func<PerceptionRuntimeRequest, CancellationToken, Task<IReadOnlyList<IPerceptionSource>>>> Builders =
        new Dictionary<string, Func<PerceptionRuntimeRequest, CancellationToken, Task<IReadOnlyList<IPerceptionSource>>>>(StringComparer.Ordinal) {
            [PerceptionProviderIds.Environment] = EnvironmentPerceptionProvider.CreateAsync,
            [PerceptionProviderIds.Background] = BackgroundPerceptionProvider.CreateAsync,
            [PerceptionProviderIds.Situation] = SituationPerceptionProvider.CreateAsync,
            [PerceptionProviderIds.LongTaskPump] = LongTaskPumpProvider.CreateAsync,
            [PerceptionProviderIds.ToolTaskWatchdog] = WatchdogPerceptionProvider.CreateAsync,
            [PerceptionProviderIds.DiSources] = DiPerceptionProvider.CreateAsync,
            [PerceptionProviderIds.Daemon] = DaemonPerceptionProvider.CreateAsync,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<IPerceptionRuntime?> CreateAsync(PerceptionRuntimeRequest request, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        if (!JccFeatureFlags.PerceptionEnabled) {
            Diag.WriteLine("[PERCEPTION] disabled by JCC_PERCEPTION");
            return null;
        }

        var descriptors = PerceptionCatalog.Default.Providers
            .Where(IsProviderEnabled)
            .OrderBy(static descriptor => descriptor.Order)
            .ToArray();
        var batches = await Task.WhenAll(descriptors
                .Select(descriptor => BuildOneAsync(descriptor, request, cancellationToken)))
            .ConfigureAwait(false);
        var sourceList = batches.SelectMany(static batch => batch).ToList();
        if (sourceList.Count == 0) {
            Diag.WriteLine("[PERCEPTION] skipped: no sources enabled");
            return null;
        }

        var context = request.QueryContext;
        var hasBackgroundDigest = context.ChatHistory.Any(message =>
            message.Role == MessageRole.User
            && (message.Content?.StartsWith(IBackgroundStatusDigest.MessageOpenTag, StringComparison.Ordinal) == true
                || message.Content?.StartsWith(PerceptionSession.MessageOpenTag, StringComparison.Ordinal) == true));
        bool MarkerPresent(string marker) => context.ChatHistory.Any(message =>
            message.Content?.Contains(marker, StringComparison.Ordinal) == true);
        var sessionId = request.ResolveSessionId(context) ?? "default";
        var queryId = QueryId.From(Guid.NewGuid().ToString("N")[..12]);
        var perceptionLedger = JccFeatureFlags.PerceptionLedgerEnabled
            ? PerceptionLedger.CreateDefault(SessionId.From(sessionId), queryId)
            : null;
        Diag.WriteLine($"[PERCEPTION] session sources={sourceList.Count} providers=[{string.Join(',', descriptors.Select(static d => d.Id))}] backgroundAlreadyInjected={hasBackgroundDigest}");
        return new PerceptionSession(
            sourceList, hasBackgroundDigest, MarkerPresent,
            perceptionLedger, SessionId.From(sessionId), queryId, JccFeatureFlags.PerceptionRecommendationsEnabled);
    }

    private static bool IsProviderEnabled(PerceptionProviderDescriptor descriptor) {
        if (!descriptor.Enabled) return false;
        if (string.IsNullOrWhiteSpace(descriptor.FeatureFlag)) return true;
        if (!Enum.TryParse<JccFeatureFlag>(descriptor.FeatureFlag, ignoreCase: false, out var flag)) {
            Diag.WriteLine($"[PERCEPTION] provider={descriptor.Id} 未登记 featureFlag={descriptor.FeatureFlag}，按关闭处理");
            return false;
        }
        return JccFeatureFlags.IsEnabled(flag);
    }

    private static async Task<IReadOnlyList<IPerceptionSource>> BuildOneAsync(
        PerceptionProviderDescriptor descriptor, PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!Builders.TryGetValue(descriptor.Id, out var builder)) {
            Diag.WriteLine($"[PERCEPTION] provider={descriptor.Id} 无对应构建器，已跳过");
            return [];
        }
        try {
            return await builder(request, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION] provider={descriptor.Id} 构建失败已降级: {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }
}

/// <summary>DI 独立感知源 provider（钩子/系统/待确认；后台源由 background provider 独占）。</summary>
internal static class DiPerceptionProvider {
    /// <summary>解析 DI 中注册的 IPerceptionSource 集合，过滤掉由 background provider 独占的 Kind.Background。</summary>
    public static Task<IReadOnlyList<IPerceptionSource>> CreateAsync(PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        var registered = request.ServiceProvider.GetService<IEnumerable<IPerceptionSource>>()?.ToArray() ?? [];
        if (registered.Length == 0)
            Diag.WriteLine("[PERCEPTION] IPerceptionSource enumeration unavailable; environment-only mode");
        var sources = registered
            .Where(static source => source.Kind != PerceptionSourceKind.Background)
            .ToArray();
        if (sources.Length != registered.Length)
            Diag.WriteLine($"[PERCEPTION] di-sources skipped={registered.Length - sources.Length} background source(s) owned by background provider");
        return Task.FromResult<IReadOnlyList<IPerceptionSource>>(sources);
    }
}

/// <summary>长任务目标复核泵 provider — 仅主代理接收；子代理任务由父代理约束（ADR 0223）。</summary>
internal static class LongTaskPumpProvider {
    /// <summary>按开关创建长任务目标复核源。</summary>
    public static Task<IReadOnlyList<IPerceptionSource>> CreateAsync(PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.LongTaskPumpEnabled)
            return Task.FromResult<IReadOnlyList<IPerceptionSource>>([]);
        if (JccFeatureFlags.LongTaskPumpMainOnlyEnabled && SubAgentContext.Current?.IsSubAgent == true) {
            Diag.WriteLine("[PERCEPTION] long-task-pump skipped: subagent");
            return Task.FromResult<IReadOnlyList<IPerceptionSource>>([]);
        }
        var startedAt = Stopwatch.GetTimestamp();
        IPerceptionSource source = new LongTaskPumpSource(
            () => Stopwatch.GetElapsedTime(startedAt),
            FeatureFlagCatalog.GetTimeSpan("PerceptionSession.LongTaskPumpIntervalMs"));
        return Task.FromResult<IReadOnlyList<IPerceptionSource>>([source]);
    }
}
