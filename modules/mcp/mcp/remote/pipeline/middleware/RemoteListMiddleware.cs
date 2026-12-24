namespace McpToolRegistry;


/// <summary>
/// 远程列表中间件 — 调用 ListTools/ListResources/ListPrompts
/// </summary>
public sealed partial class RemoteListMiddleware : ServiceEntity, IRemoteSyncMiddleware {

    /// <summary>
    /// 初始化 <see cref="RemoteListMiddleware"/> 实例
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public RemoteListMiddleware(ILogger<RemoteListMiddleware> logger) {
        _logger = logger;
    }
    private readonly ILogger<RemoteListMiddleware> _logger;

    /// <summary>错误行为：继续执行后续中间件</summary>
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <summary>
    /// 执行中间件逻辑 — 调用 ListTools/ListResources/ListPrompts 获取远程列表
    /// </summary>
    /// <param name="ctx">远程同步上下文</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    public async Task InvokeAsync(RemoteSyncContext ctx, MiddlewareDelegate<RemoteSyncContext> next, CancellationToken ct) {
        if (ctx.Client is null) {
            await next(ctx, ct).ConfigureAwait(false);
            return;
        }

        try {
            switch (ctx.Operation) {
                case RemoteSyncOperation.Tools:
                if (!await TrySyncToolsAsync(ctx, ct).ConfigureAwait(false)) {
                    await next(ctx, ct).ConfigureAwait(false);
                    return;
                }
                break;

                case RemoteSyncOperation.Resources:
                if (!await TrySyncResourcesAsync(ctx, ct).ConfigureAwait(false)) {
                    await next(ctx, ct).ConfigureAwait(false);
                    return;
                }
                break;

                case RemoteSyncOperation.Prompts:
                if (!await TrySyncPromptsAsync(ctx, ct).ConfigureAwait(false)) {
                    await next(ctx, ct).ConfigureAwait(false);
                    return;
                }
                break;
            }

            ctx.Success = true;
        } catch (Exception ex) {
            _logger.LogError(ex, "从远程客户端 {ClientId} 同步{Operation}失败", ctx.ClientId, ctx.Operation);
            ctx.Success = false;
            ctx.ErrorMessage = ex.Message;
        }

        await next(ctx, ct).ConfigureAwait(false);
    }

    private async Task<bool> TrySyncToolsAsync(RemoteSyncContext ctx, CancellationToken ct) {
        if (ctx.Client is null) return false;

        var toolsResult = await ctx.Client.ListToolsAsync(ct).ConfigureAwait(false);
        if (!toolsResult.Success) {
            ctx.Success = false;
            ctx.ErrorMessage = toolsResult.ErrorMessage;
            return false;
        }

        ctx.ToolsResult = toolsResult;
        ctx.SyncedNames = toolsResult.GetData()
            .Select(t => McpNameNormalizer.BuildMcpToolName(ctx.ClientId.Value, t.Name))
            .ToList();

        _logger.LogInformation(
            "从远程客户端 {ClientId} 列出了 {Count} 个工具",
            ctx.ClientId, toolsResult.GetData().Count);
        return true;
    }

    private async Task<bool> TrySyncResourcesAsync(RemoteSyncContext ctx, CancellationToken ct) {
        if (ctx.Client is null) return false;

        var resourcesResult = await ctx.Client.ListResourcesAsync(ct).ConfigureAwait(false);
        if (!resourcesResult.Success) {
            ctx.Success = false;
            ctx.ErrorMessage = resourcesResult.ErrorMessage;
            return false;
        }

        ctx.SyncedNames = resourcesResult.GetData()
            .Select(r => r.Uri)
            .ToList();

        _logger.LogInformation(
            "从远程客户端 {ClientId} 列出了 {Count} 个资源",
            ctx.ClientId, resourcesResult.GetData().Count);
        return true;
    }

    private async Task<bool> TrySyncPromptsAsync(RemoteSyncContext ctx, CancellationToken ct) {
        if (ctx.Client is null) return false;

        var promptsResult = await ctx.Client.ListPromptsAsync(ct).ConfigureAwait(false);
        if (!promptsResult.Success) {
            ctx.Success = false;
            ctx.ErrorMessage = promptsResult.ErrorMessage;
            return false;
        }

        ctx.SyncedNames = promptsResult.GetData()
            .Select(p => p.Name)
            .ToList();

        _logger.LogInformation(
            "从远程客户端 {ClientId} 列出了 {Count} 个提示模板",
            ctx.ClientId, promptsResult.GetData().Count);
        return true;
    }
}