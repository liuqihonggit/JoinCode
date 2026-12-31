namespace Core.Agents.Worktree;

/// <summary>
/// Worktree 恢复中间件 — 检查现有 worktree 是否可恢复，命中时短路
/// 对齐 TS readWorktreeHeadSha：直接读取 .git 指针文件获取 HEAD SHA（无子进程，~15ms 优化）
/// </summary>
public sealed partial class WorktreeRecoveryMiddleware : ServiceEntity, IWorktreeCreateMiddleware {

    /// <summary>
    /// 构造 WorktreeRecoveryMiddleware 实例，注入文件操作服务、延迟加载的管道操作、时钟服务及日志器
    /// </summary>
    public WorktreeRecoveryMiddleware(IFileOperationService fs, Lazy<IWorktreePipelineOperations> worktreeService, IClockService clock, ILogger<WorktreeRecoveryMiddleware>? logger = null) {
        _fs = fs;
        _worktreeService = worktreeService;
        _clock = clock;
        _logger = logger;
    }
    private readonly IFileOperationService _fs;
    private readonly ILogger<WorktreeRecoveryMiddleware>? _logger;
    private readonly Lazy<IWorktreePipelineOperations> _worktreeService;
    private readonly IClockService _clock;

    /// <summary>中间件错误处理策略：继续执行后续中间件</summary>
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <summary>执行优先级:恢复检查在 GitRoot 之后</summary>
    public int Order => 300;

    /// <summary>
    /// 执行 worktree 恢复检查：若现有 worktree 可恢复则短路并设置恢复会话；否则填充默认路径与分支后继续
    /// </summary>
    /// <param name="context">worktree 创建上下文</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(WorktreeCreateContext context, MiddlewareDelegate<WorktreeCreateContext> next, CancellationToken ct) {
        WorktreeContextEnricher.EnsureGitRoot(context, _fs);
        var worktreePath = DirectoryPath.From(AgentWorktreeSession.GenerateWorktreePath(context.GitRoot.Value, context.AgentId));
        var branchName = GitBranchName.From(AgentWorktreeSession.GenerateBranchName(context.AgentId));

        var existingHeadSha = await ReadWorktreeHeadSha(worktreePath.Value).ConfigureAwait(false);
        if (existingHeadSha is not null) {
            await HandleRecoveryAsync(context, worktreePath, branchName, existingHeadSha.Value).ConfigureAwait(false);
            return;
        }

        if (context.WorktreePath.IsEmpty) {
            context.WorktreePath = worktreePath;
        }
        if (context.BranchName.IsEmpty) {
            context.BranchName = branchName;
        }

        await next(context, ct).ConfigureAwait(false);
    }

    private async Task HandleRecoveryAsync(
        WorktreeCreateContext context,
        DirectoryPath worktreePath,
        GitBranchName branchName,
        CommitSha headSha) {
        _logger?.LogInformation("恢复现有 worktree: {WorktreePath}, Agent: {AgentId}", worktreePath, context.AgentId);

        try {
            _fs.SetDirectoryLastWriteTimeUtc(worktreePath.Value, _clock.GetUtcNow());
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "更新 worktree mtime 失败: {Path}", worktreePath);
        }

        context.WorktreePath = worktreePath;
        context.BranchName = branchName;
        context.BaseCommitSha = headSha;
        WorktreeCanonicalRecord.Ensure(context);
#pragma warning disable JCC9305 // 借用来源：规范记录由 EntityResolver 注册表持有，本方法只读不拥有所有权
        var record = WorktreeCanonicalRecord.Resolve(context.WorktreeObjectId);
#pragma warning restore JCC9305
        if (record is null) {
            context.Fail("Worktree 规范记录解析失败");
            return;
        }

        var existingSession = WorktreeCanonicalRecord.BuildSession(
            record, context, _clock.GetUtcNow(), existed: true, creationDurationMs: null, sparsePaths: null);

        await _worktreeService.Value.SaveSessionAsync(existingSession).ConfigureAwait(false);

        context.IsRecovery = true;
        context.RecoveredSession = existingSession;
        context.Result = WorktreeCreateResult.SuccessResult(existingSession, true);
    }

    private async Task<CommitSha?> ReadWorktreeHeadSha(string worktreePath) {
        try {
            var gitFile = _fs.CombinePath(worktreePath, ".git");
            if (!_fs.FileExists(gitFile)) return null;

            var readResult = await _fs.ReadFileAsync(gitFile).ConfigureAwait(false);
            if (!readResult.Success) return null;

            var content = readResult.Content.Trim();
            if (!content.StartsWith("gitdir: ", StringComparison.OrdinalIgnoreCase)) return null;

            var gitdirRelative = content["gitdir: ".Length..].Trim();
            var gitdirAbs = _fs.CombinePath(worktreePath, gitdirRelative);
            var normalizedGitdir = Path.GetFullPath(gitdirAbs);

            var headFile = _fs.CombinePath(normalizedGitdir, "HEAD");
            if (!_fs.FileExists(headFile)) return null;

            var headReadResult = await _fs.ReadFileAsync(headFile).ConfigureAwait(false);
            if (!headReadResult.Success) return null;

            var headContent = headReadResult.Content.Trim();

            if (headContent.StartsWith("ref: ", StringComparison.OrdinalIgnoreCase)) {
                var refPath = headContent["ref: ".Length..].Trim();
                var refFile = _fs.CombinePath(normalizedGitdir, refPath);
                if (!_fs.FileExists(refFile)) return null;

                var refReadResult = await _fs.ReadFileAsync(refFile).ConfigureAwait(false);
                return refReadResult.Success
                    ? TryParseObjectId(refReadResult.Content.Trim())
                    : null;
            }

            return TryParseObjectId(headContent);
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "读取 worktree HEAD SHA 失败: {Path}", worktreePath);
            return null;
        }
    }

    private static CommitSha? TryParseObjectId(string text)
        => text.Length is 40 or 64 && CommitSha.TryParse(text, out var sha) ? sha : null;
}