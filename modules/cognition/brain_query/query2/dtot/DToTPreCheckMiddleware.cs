namespace Core.Query.DToT;

/// <summary>
/// D-ToT 确定性前置检查中间件 — 挂在 query-pipeline，priority=150（预算记账与 LLM 调用之前）。
/// <para>
/// 失败必须放行：D-ToT 是增强而不是关卡（开心路径哲学）。开关关闭、加载失败、超时、
/// 状态机任何异常，统一记为 <c>__fail_open__</c> 并调用 <c>next</c>。
/// </para>
/// <para>
/// 真短路：S5 判定 purpose 时输出确定性回显并<b>不调用 next</b>——本轮零 LLM 调用，
/// 不依赖提示词说服模型"不要重新规划"。
/// </para>
/// </summary>
[Register(typeof(IQueryMiddleware), ServiceLifetime.Singleton)]
public sealed partial class DToTPreCheckMiddleware : ServiceEntity, IQueryMiddleware {
    private static readonly string FallbackQuestions =
        "该任务在历史记录中已有实现痕迹。为避免重复规划，请先确认本次意图（回复序号或关键词）：\n" +
        "1. purpose — 我只是想了解现状 / 验证实现\n" +
        "2. defect — 我发现了缺陷，需要修复\n" +
        "3. requirement_change — 技术要求发生变化";

    private readonly IFileSystem _fileSystem;
    private readonly IGitCommandRunner? _gitCommandRunner;
    private readonly ILogger<DToTPreCheckMiddleware>? _logger;
    private readonly Lazy<DToTGraphCatalog> _catalog;
    private readonly DToTStateStore _stateStore;

    /// <summary>
    /// 构造中间件。
    /// </summary>
    /// <param name="fileSystem">文件系统抽象（状态快照与外部 yml 覆盖）。</param>
    /// <param name="gitCommandRunner">git 执行器（可选，缺失时跳过 git 检索路）。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    public DToTPreCheckMiddleware(IFileSystem fileSystem, IGitCommandRunner? gitCommandRunner = null, ILogger<DToTPreCheckMiddleware>? logger = null) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _gitCommandRunner = gitCommandRunner;
        _logger = logger;
        _catalog = new Lazy<DToTGraphCatalog>(() => DToTGraphLoader.LoadConfigured(_fileSystem), LazyThreadSafetyMode.ExecutionAndPublication);
        _stateStore = new DToTStateStore(_fileSystem);
    }

    /// <summary>错误处理策略 — 继续执行（D-ToT 不可阻断查询）。</summary>
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <summary>测试注入：替换图定义。</summary>
    internal DToTGraphCatalog? CatalogOverride { get; init; }

    /// <summary>测试注入：替换探针执行器。</summary>
    internal IDToTProbeExecutor? ProbeExecutorOverride { get; init; }

    /// <summary>测试注入：替换状态快照存储。</summary>
    internal DToTStateStore? StateStoreOverride { get; init; }

    /// <summary>
    /// 执行前置检查。
    /// </summary>
    /// <param name="context">中间件上下文。</param>
    /// <param name="next">下一委托。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>表示异步操作的任务。</returns>
    public async Task InvokeAsync(QueryMiddlewareContext context, MiddlewareDelegate<QueryMiddlewareContext> next, CancellationToken ct) {
        if (!DToTFeatureSwitch.IsEnabled()) {
            Diag.WriteLine("[DTOT-ENTER] 开关关闭（JCC_DTOT=0）→ 放行");
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        var sessionId = context.Options?.SessionId ?? SessionIdFactory.DefaultSessionId;
        var userInput = StripSystemReminders(context.UserInput);
        Diag.WriteLine($"[DTOT-ENTER] session={sessionId}, input={Truncate(userInput, 80)}");

        var passThrough = true;
        try {
            var catalog = CatalogOverride ?? _catalog.Value;
            var store = StateStoreOverride ?? _stateStore;
            var stateId = DToTStateStore.BuildStateId(sessionId);
            var snapshot = store.TryLoad(sessionId);
            var resuming = snapshot is not null && IsClarifyNode(snapshot.CurrentNodeId);
            if (snapshot is not null && resuming) {
                Diag.WriteLine($"[DTOT-RESUME] 命中 S3 快照: {snapshot.CurrentNodeId}, turns={snapshot.S3Turns}");
            }

            var probes = ProbeExecutorOverride ?? new DToTProbeExecutor(Environment.CurrentDirectory, _gitCommandRunner, _fileSystem);
            var machine = new DToTStateMachine(catalog.Graph, probes, ResolveQuestions());

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(catalog.Graph.Budget.TotalMs);

            DToTRunResult? result = null;
            try {
                result = await machine.RunAsync(sessionId, stateId, userInput, resuming ? snapshot : null, timeout.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                Diag.WriteLine($"[DTOT-TIMEOUT] 预算 {catalog.Graph.Budget.TotalMs}ms 用尽 → 放行");
            }

            if (result is null) {
                return;
            }

            switch (result.Terminal) {
                case DToTTerminal.Suspended:
                    store.Save(result.Snapshot);
                    Diag.WriteLine($"[DTOT-S3] 追问已输出，本轮结束（停在 {result.SuspendNodeId}）");
                    context.PublishOutput(new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = result.OutputText ?? string.Empty });
                    passThrough = false;
                    break;

                case DToTTerminal.ShortCircuitEcho:
                    store.Save(result.Snapshot);
                    Diag.WriteLine("[DTOT-SHORT-CIRCUIT] 确定性回显，未调用模型");
                    context.PublishOutput(new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = result.OutputText ?? string.Empty });
                    passThrough = false;
                    break;

                case DToTTerminal.Pass:
                    if (resuming) {
                        store.Save(result.Snapshot);
                    }
                    Diag.WriteLine("[DTOT-PASS] 放行旧链路");
                    break;

                default:
                    Diag.WriteLine("[DTOT-FAIL-OPEN] 状态机未得出可判定路径 → 放行");
                    break;
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[DTOT-FAIL-OPEN] 前置检查异常 → 放行: {ex.Message}");
            _logger?.LogDebug(ex, "[DToT] 前置检查异常，已放行");
        }

        // next 必须在 try/catch 之外调用：D-ToT 只保护自己的前置检查，不得吞掉/重放下游异常
        if (passThrough) {
            await next(context, ct).ConfigureAwait(false);
        }
    }

    private static string ResolveQuestions() {
        try {
            var resource = PromptResourceLoader.Default.GetRequired("clarify_intent");
            return resource.Blocks.TryGetValue("questions", out var questions) ? questions : FallbackQuestions;
        } catch (Exception ex) {
            Diag.WriteLine($"[DTOT-S3] 读取追问文本失败，用内置兜底: {ex.Message}");
            return FallbackQuestions;
        }
    }

    private static bool IsClarifyNode(string nodeId) =>
        string.Equals(nodeId, DToTNodes.ClarifyIntent, StringComparison.Ordinal)
        || string.Equals(nodeId, DToTNodes.ClarifyFallback, StringComparison.Ordinal);

    private static string Truncate(string value, int max) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Length <= max ? value : value[..max] + "...";

    /// <summary>剔除上游注入的 &lt;system-reminder&gt; 块——它是提示词而非任务描述，混入会污染关键词检索。</summary>
    private static string StripSystemReminders(string? input) {
        if (string.IsNullOrEmpty(input) || !input.Contains(OpenTag, StringComparison.Ordinal)) {
            return input ?? string.Empty;
        }

        var builder = new StringBuilder(input.Length);
        var index = 0;
        while (index < input.Length) {
            var start = input.IndexOf(OpenTag, index, StringComparison.Ordinal);
            if (start < 0) {
                builder.Append(input, index, input.Length - index);
                break;
            }

            builder.Append(input, index, start - index);
            var end = input.IndexOf(CloseTag, start, StringComparison.Ordinal);
            if (end < 0) {
                break;
            }

            index = end + CloseTag.Length;
        }

        return builder.ToString().Trim();
    }

    private const string OpenTag = "<system-reminder>";
    private const string CloseTag = "</system-reminder>";
}
