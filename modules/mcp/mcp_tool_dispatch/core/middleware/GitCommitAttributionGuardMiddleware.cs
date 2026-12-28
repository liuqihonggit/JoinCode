namespace McpToolRegistry;

/// <summary>
/// git_commit AI 署名守卫中间件 — 检查 commit 消息是否携带 AI 工具署名行（ADR 0258）。
/// <para>
/// 命中 <c>Co-Authored-By: Claude/Doubao/...</c>、<c>Claude-Session:</c>、<c>Generated with Claude Code</c> 等即拒绝执行并提示重写；
/// 检查逻辑委托给 CommitAttributionGuard，/commit 斜杠命令与 PR 正文剥离共用同一检查器。
/// </para>
/// </summary>
public sealed partial class GitCommitAttributionGuardMiddleware : ServiceEntity, IToolExecutionMiddleware {
    private const string GitCommitToolName = "git_commit";
    private const string MessageParam = "message";

    /// <summary>错误处理行为 — Continue 表示不中断管道。</summary>
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <summary>工具执行前检查 git_commit 消息是否含 AI 署名，命中则拒绝执行。</summary>
    /// <param name="context">工具执行上下文</param>
    /// <param name="next">下一层中间件委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task InvokeAsync(ToolExecutionContext context, MiddlewareDelegate<ToolExecutionContext> next, CancellationToken ct) {
        if (JccFeatureFlags.ProjectFootprintAttributionGuardEnabled && IsAiAttributionCommit(context)) {
            context.Deny(CommitAttributionGuard.BuildDenyReason());
            return;
        }
        await next(context, ct).ConfigureAwait(false);
    }

    /// <summary>检查 git_commit 消息是否含 AI 署名行。</summary>
    /// <param name="context">工具执行上下文</param>
    /// <returns>true 表示命中 AI 署名；false 表示正常或非 git_commit 工具</returns>
    internal static bool IsAiAttributionCommit(ToolExecutionContext context) {
        if (!string.Equals(context.ToolName, GitCommitToolName, StringComparison.Ordinal))
            return false;
        if (!context.Arguments.TryGetValue(MessageParam, out var msgEl) || msgEl.ValueKind != JsonValueKind.String)
            return false;
        return CommitAttributionGuard.ContainsAiAttribution(msgEl.GetString());
    }
}