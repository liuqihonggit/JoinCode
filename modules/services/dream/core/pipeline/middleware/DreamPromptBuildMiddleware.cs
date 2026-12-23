namespace JoinCode.Dream.Pipeline;

/// <summary>
/// Dream 提示构建中间件 — 构建系统提示与用户提示,用于 Dream 整合阶段。
/// MemoryWiringDreamPersist 启用时改为固定预算元记忆模式（当前元记忆 + 会话摘录 → 完整替换正文）。
/// </summary>
public sealed partial class DreamPromptBuildMiddleware : ServiceEntity, IDreamMiddleware {
    private readonly IFileSystem? _fileSystem;
    private readonly AutoDreamConfig? _config;

    /// <summary>
    /// 构造提示构建中间件
    /// </summary>
    /// <param name="fileSystem">文件系统（可选，缺省时回退旧提示词）</param>
    /// <param name="config">Dream 配置（可选，提供 ProjectDir）</param>
    public DreamPromptBuildMiddleware(IFileSystem? fileSystem = null, AutoDreamConfig? config = null) {
        _fileSystem = fileSystem;
        _config = config;
    }

    /// <summary>
    /// 执行中间件 — 构建系统/用户提示并填充上下文,然后调用后续中间件
    /// </summary>
    /// <param name="ctx">Dream 管道上下文</param>
    /// <param name="next">后续中间件委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    public async Task InvokeAsync(DreamContext ctx, MiddlewareDelegate<DreamContext> next, CancellationToken ct) {
        if (_fileSystem is not null && DreamMetaMemoryStore.IsEnabled) {
            var prompts = await DreamMetaMemoryStore.BuildPromptsAsync(
                _fileSystem, _config, ctx.SessionIds, ct).ConfigureAwait(false);
            ctx.SystemPrompt = prompts.SystemPrompt;
            ctx.UserPrompt = prompts.UserPrompt;
            ctx.MetaMemoryPersistEnabled = true;
        } else {
            ctx.SystemPrompt = ConsolidationPrompt.BuildPrompt("memory/", "sessions/", ConsolidationPrompt.ToolConstraints);
            ctx.UserPrompt = ConsolidationPrompt.BuildExtraContext(ctx.SessionIds, ConsolidationPrompt.ToolConstraints);
        }
        ctx.PromptBuilt = true;

        await next(ctx, ct).ConfigureAwait(false);
    }
}