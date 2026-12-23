namespace JoinCode.Dream.Pipeline;


/// <summary>
/// 做梦回合记录中间件 — 将合并结果记录为回合、完成任务并设置成功结果。
/// 元记忆模式下先把整合结果按固定预算校验并落盘到规范 .jcc/MEMORY.md；超限/空内容拒绝且任务标记失败。
/// </summary>
public sealed partial class DreamRecordTurnMiddleware : ServiceEntity, IDreamMiddleware {
    private readonly IDreamTaskRegistry _taskRegistry;
    private readonly IFileSystem? _fileSystem;
    private readonly AutoDreamConfig? _config;
    private readonly ILogger<DreamRecordTurnMiddleware>? _logger;

    /// <summary>
    /// 构造做梦回合记录中间件
    /// </summary>
    /// <param name="taskRegistry">做梦任务注册表</param>
    /// <param name="fileSystem">文件系统（可选，缺省时仅记录回合不落盘）</param>
    /// <param name="config">Dream 配置（可选，提供 ProjectDir）</param>
    /// <param name="logger">可选日志记录器</param>
    public DreamRecordTurnMiddleware(
        IDreamTaskRegistry taskRegistry,
        IFileSystem? fileSystem = null,
        AutoDreamConfig? config = null,
        ILogger<DreamRecordTurnMiddleware>? logger = null) {
        _taskRegistry = taskRegistry;
        _fileSystem = fileSystem;
        _config = config;
        _logger = logger;
    }

    /// <summary>
    /// 处理做梦上下文 — 记录回合、完成任务并设置成功结果后传递给下游
    /// </summary>
    /// <param name="ctx">做梦上下文</param>
    /// <param name="next">下游中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(DreamContext ctx, MiddlewareDelegate<DreamContext> next, CancellationToken ct) {
        var taskId = ctx.TaskId ?? throw new InvalidOperationException("TaskId is not set. Ensure DreamTaskRegisterMiddleware runs first.");
        var consolidationResult = ctx.ConsolidationResult ?? throw new InvalidOperationException("ConsolidationResult is not set. Ensure DreamLlmConsolidateMiddleware runs first.");

        var turnText = consolidationResult;
        IReadOnlyList<string> touchedPaths = Array.Empty<string>();
        if (ctx.MetaMemoryPersistEnabled && _fileSystem is not null && DreamMetaMemoryStore.IsEnabled) {
            var persist = await DreamMetaMemoryStore.TryPersistAsync(_fileSystem, _config, consolidationResult, ct).ConfigureAwait(false);
            if (!persist.Success || persist.Path is not { } persistedPath) {
                _logger?.LogWarning("[Dream] 元记忆落盘失败: {Message}", persist.Message);
                await _taskRegistry.AddDreamTurnAsync(
                    taskId,
                    new DreamTurn { Text = consolidationResult, ToolUseCount = 0 },
                    Array.Empty<string>(),
                    ct).ConfigureAwait(false);
                await _taskRegistry.FailDreamTaskAsync(taskId, ct).ConfigureAwait(false);
                ctx.Result = DreamResult.Failure($"Dream 整合结果未落盘: {persist.Message}");
                return;
            }

            turnText = persist.Content;
            touchedPaths = [persistedPath];
            _logger?.LogInformation("[Dream] 元记忆已落盘 path={Path} chars={Chars}", persistedPath, persist.Chars);
        }

        await _taskRegistry.AddDreamTurnAsync(
            taskId,
            new DreamTurn { Text = turnText, ToolUseCount = 0 },
            touchedPaths,
            ct).ConfigureAwait(false);
        ctx.TurnRecorded = true;

        await _taskRegistry.CompleteDreamTaskAsync(taskId, ct).ConfigureAwait(false);
        ctx.TaskCompleted = true;

        // TASK071 服务域-② — 合并成功落锁（mtime=now 跨重启持久，时间门下次生效；对齐 TS markConsolidated）
        if (ctx.Lock is not null) {
            await ctx.Lock.WriteNowAsync(ct).ConfigureAwait(false);
        }

        ctx.Result = DreamResult.Success(turnText, taskId, ctx.SessionIds.Count(), 0);

        await next(ctx, ct).ConfigureAwait(false);
    }
}