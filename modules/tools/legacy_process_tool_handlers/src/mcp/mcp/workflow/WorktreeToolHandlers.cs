


namespace McpToolDispatch;

/// <summary>
/// Worktree工具处理器 - 提供Git Worktree隔离管理功能
/// </summary>
[McpToolDispatch(ToolCategory.Worktree)]
public class WorktreeToolHandlers {
    private readonly IAgentWorktreeService _worktreeService;
    private readonly IWorktreeMergeService _mergeService;
    private readonly IFileSystem _fs;
    private readonly IAgentWorktreeManager? _worktreeManager;

    /// <summary>
    /// 初始化 Worktree 工具处理器
    /// </summary>
    /// <param name="worktreeService">Worktree 服务实例</param>
    /// <param name="mergeService">Worktree 合并服务实例</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="worktreeManager">可选 Worktree 管理器,用于跨进程强制清理</param>
    public WorktreeToolHandlers(IAgentWorktreeService worktreeService, IWorktreeMergeService mergeService, IFileSystem fs, IAgentWorktreeManager? worktreeManager = null) {
        ArgumentNullException.ThrowIfNull(worktreeService);
        ArgumentNullException.ThrowIfNull(mergeService);
        ArgumentNullException.ThrowIfNull(fs);
        _worktreeService = worktreeService;
        _mergeService = mergeService;
        _fs = fs;
        _worktreeManager = worktreeManager;
    }

    /// <summary>
    /// 创建代理Worktree
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeCreate, "Create a Git Worktree isolated environment for an agent", "worktree")]
    public async Task<ToolResult> WorktreeCreateAsync(
        [McpToolParameter("Agent ID")] string agent_id,
        [McpToolParameter("Git repository root directory (optional, auto-detected)", Required = false)] string? git_root = null,
        [McpToolParameter("Base branch or commit (optional)", Required = false)] string? base_branch = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(agent_id)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorktreeAgentIdCannotBeEmpty)).Build();
        }

        var options = new WorktreeOptions {
            BaseBranch = base_branch
        };

        var result = await _worktreeService.CreateAgentWorktreeAsync(AgentId.From(agent_id), git_root, options, cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorktreeCreateFailed, result.ErrorMessage)).Build();
        }

        var session = result.Session ?? throw new InvalidOperationException("Session is required.");
        var response = new System.Text.StringBuilder();
        response.AppendLine($"{StatusSymbol.Tick.ToValue()} {L.T(StringKey.WorktreeCreateSuccess)}");
        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeLabelAgentId, agent_id));
        response.AppendLine(L.T(StringKey.WorktreeLabelPath, session.WorktreePath));
        response.AppendLine(L.T(StringKey.WorktreeLabelBranch, session.BranchName.Value));

        if (session.BaseCommitSha?.IsEmpty == false) {
            var baseCommit = session.BaseCommitSha.Value.Value;
            response.AppendLine(L.T(StringKey.WorktreeLabelBaseCommit, baseCommit[..Math.Min(8, baseCommit.Length)]));
        }

        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeAgentIsolationNote));

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 移除代理Worktree
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeRemove, "Remove an agent's Git Worktree", "worktree")]
    public async Task<ToolResult> WorktreeRemoveAsync(
        [McpToolParameter("Agent ID")] string agent_id,
        [McpToolParameter("Force remove (even with uncommitted changes)", Required = false, DefaultValue = "false")] bool? force = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(agent_id)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorktreeAgentIdCannotBeEmpty)).Build();
        }

        // 先检查是否有未提交更改
        var session = await _worktreeService.GetSessionAsync(AgentId.From(agent_id)).ConfigureAwait(false);
        if (session != null) {
            var hasChanges = await _worktreeService.HasUncommittedChangesAsync(session.WorktreePath.Value, cancellationToken).ConfigureAwait(false);
            if (hasChanges && force != true) {
                return ToolResultBuilder.Error()
                    .WithText(L.T(StringKey.WorktreeUncommittedChangesWarning))
                    .Build();
            }
        }

        // 优先走 worktreeService(同进程),失败时走 worktreeManager(跨进程重建+直接 git 命令)
        var result = await _worktreeService.RemoveAgentWorktreeAsync(AgentId.From(agent_id), force ?? false, cancellationToken).ConfigureAwait(false);
        if (!result.Success && _worktreeManager is not null) {
            var cleanupDetail = await _worktreeManager.ForceRemoveWorktreeAsync(AgentId.From(agent_id), cancellationToken).ConfigureAwait(false);
            if (!cleanupDetail.Kept && cleanupDetail.WorktreePath is null) {
                result = WorktreeCleanupResult.SuccessResult(force ?? false);
            }
        }

        if (!result.Success) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorktreeRemoveFailed, result.ErrorMessage)).Build();
        }

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{StatusSymbol.Tick.ToValue()} {L.T(StringKey.WorktreeRemoved)}");
        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeLabelAgentId, agent_id));

        if (result.Forced) {
            response.AppendLine($"{StatusSymbol.Warning.ToValue()} {L.T(StringKey.WorktreeForceRemoveNote)}");
        }

        if (!string.IsNullOrEmpty(result.BlockReason)) {
            response.AppendLine(L.T(StringKey.WorktreeLabelBlockReason, result.BlockReason));
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 列出所有Worktree会话
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeList, "List all active Worktree sessions", "worktree")]
    public async Task<ToolResult> WorktreeListAsync(
        CancellationToken cancellationToken = default) {
        var sessions = await _worktreeService.GetAllSessionsAsync(cancellationToken).ConfigureAwait(false);

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{ObjectSymbol.Directory.ToValue()} {L.T(StringKey.WorktreeSessionList)}");
        response.AppendLine(L.T(StringKey.WorktreeActiveSessionCount, sessions.Count()));
        response.AppendLine();

        if (!sessions.Any()) {
            response.AppendLine(L.T(StringKey.WorktreeNoActiveSessions));
        } else {
            foreach (var session in sessions.OrderBy(s => s.CreatedAt)) {
                response.AppendLine($"{ObjectSymbol.Directory.ToValue()} [{session.AgentId}]");
                response.AppendLine($"   {L.T(StringKey.WorktreeLabelPath, session.WorktreePath)}");
                response.AppendLine($"   {L.T(StringKey.WorktreeLabelBranch, session.BranchName.Value)}");
                response.AppendLine($"   {L.T(StringKey.WorktreeLabelCreated, $"{session.CreatedAt:yyyy-MM-dd HH:mm:ss}")}");
                response.AppendLine();
            }
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 获取Worktree会话详情
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeStatus, "Get detailed status of an agent's Worktree", "worktree")]
    public async Task<ToolResult> WorktreeStatusAsync(
        [McpToolParameter("Agent ID")] string agent_id,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(agent_id)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorktreeAgentIdCannotBeEmpty)).Build();
        }

        var session = await _worktreeService.GetSessionAsync(AgentId.From(agent_id)).ConfigureAwait(false);

        if (session == null) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.WorktreeSessionNotFound, agent_id)).Build();
        }

        // 检查状态
        var hasChanges = await _worktreeService.HasUncommittedChangesAsync(session.WorktreePath.Value, cancellationToken).ConfigureAwait(false);
        var hasUnpushed = await _worktreeService.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha?.Value, cancellationToken).ConfigureAwait(false);

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{ObjectSymbol.List.ToValue()} {L.T(StringKey.WorktreeStatusLabel, agent_id)}");
        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeLabelPath, session.WorktreePath));
        response.AppendLine(L.T(StringKey.WorktreeLabelBranch, session.BranchName.Value));
        response.AppendLine(L.T(StringKey.WorktreeLabelGitRoot, session.GitRootPath.Value));

        if (session.BaseCommitSha?.IsEmpty == false) {
            var baseCommit = session.BaseCommitSha.Value.Value;
            response.AppendLine(L.T(StringKey.WorktreeLabelBaseCommit, baseCommit[..Math.Min(8, baseCommit.Length)]));
        }

        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeUncommittedChanges, hasChanges ? $"{StatusSymbol.Warning.ToValue()} {L.T(StringKey.WorktreeHasChanges)}" : $"{StatusSymbol.Tick.ToValue()} {L.T(StringKey.WorktreeNoChanges)}"));
        response.AppendLine(L.T(StringKey.WorktreeUnpushedCommits, hasUnpushed ? $"{ObjectSymbol.ArrowUp.ToValue()} {L.T(StringKey.WorktreeHasUnpushed)}" : $"{StatusSymbol.Tick.ToValue()} {L.T(StringKey.WorktreeNoUnpushed)}"));
        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeLabelCreateTime, $"{session.CreatedAt:yyyy-MM-dd HH:mm:ss}"));

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 清理过期Worktree
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeCleanup, "Clean up stale Worktree sessions", "worktree")]
    public async Task<ToolResult> WorktreeCleanupAsync(
        [McpToolParameter("Stale timeout in hours (default 24)", Required = false)] int? stale_hours = null,
        [McpToolParameter("Confirm execution (enter 'yes' to confirm)")] string? confirm = null,
        CancellationToken cancellationToken = default) {
        if (confirm != "yes") {
            return ToolResultBuilder.Error()
                .WithText(L.T(StringKey.WorktreeConfirmCleanup))
                .Build();
        }

        var options = new WorktreeOptions {
            StaleTimeoutHours = stale_hours ?? 24
        };

        var cleanedCount = await _worktreeService.CleanupStaleWorktreesAsync(options, cancellationToken).ConfigureAwait(false);

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{ObjectSymbol.Clean.ToValue()} {L.T(StringKey.WorktreeCleanupComplete)}");
        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeLabelStaleHours, options.StaleTimeoutHours));
        response.AppendLine(L.T(StringKey.WorktreeLabelCleanedCount, cleanedCount));

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 查找Git仓库根目录
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeFindGit, "Find the Git repository root directory for a given path", "worktree")]
    public async Task<ToolResult> WorktreeFindGitAsync(
        [McpToolParameter("Start path (optional, defaults to current directory)", Required = false)] string? start_path = null,
        CancellationToken cancellationToken = default) {
        var path = start_path ?? _fs.GetCurrentDirectory();
        var gitRoot = await _worktreeService.FindGitRootAsync(path).ConfigureAwait(false);

        if (string.IsNullOrEmpty(gitRoot)) {
            return ToolResultBuilder.Error()
                .WithText(L.T(StringKey.WorktreeGitRootNotFound, path))
                .Build();
        }

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{ObjectSymbol.Search.ToValue()} {L.T(StringKey.WorktreeGitRootTitle)}");
        response.AppendLine();
        response.AppendLine(L.T(StringKey.WorktreeLabelStartPath, path));
        response.AppendLine(L.T(StringKey.WorktreeLabelGitRootPath, gitRoot));

        // 列出Worktree
        var worktrees = await _worktreeService.ListWorktreesAsync(gitRoot, cancellationToken).ConfigureAwait(false);

        if (worktrees.Count > 0) {
            response.AppendLine();
            response.AppendLine(L.T(StringKey.WorktreeExistingCount, worktrees.Count));
            response.Append(string.Join(Environment.NewLine, worktrees.Select(wt => $"  - {wt}")));
            response.AppendLine();
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 列出所有Worktree
    /// </summary>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeListAll, "List all Worktrees in a Git repository", "worktree")]
    public async Task<ToolResult> WorktreeListAllAsync(
        [McpToolParameter("Git repository root directory (optional, auto-detected)", Required = false)] string? git_root = null,
        CancellationToken cancellationToken = default) {
        var worktrees = await _worktreeService.ListWorktreesAsync(git_root, cancellationToken).ConfigureAwait(false);

        var response = new System.Text.StringBuilder();
        response.AppendLine($"{ObjectSymbol.Directory.ToValue()} {L.T(StringKey.WorktreeListTitle)}");
        response.AppendLine(L.T(StringKey.WorktreeTotalCount, worktrees.Count));
        response.AppendLine();

        if (worktrees.Count == 0) {
            response.AppendLine(L.T(StringKey.WorktreeNoWorktrees));
        } else {
            response.Append(string.Join(Environment.NewLine, worktrees.Select(wt => {
                var isMain = !wt.Contains("worktrees");
                var icon = isMain ? StatusSymbol.Stop.ToValue() : ObjectSymbol.Directory.ToValue();
                return $"{icon} {wt}";
            })));
            response.AppendLine();
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 将源 Worktree 的变更合并到目标 Worktree
    /// </summary>
    /// <param name="source_worktree_path">源 worktree 路径（要合并变更的 worktree）</param>
    /// <param name="target_worktree_path">目标 worktree 路径（接收变更的 worktree）</param>
    /// <param name="strategy">合并策略：fail/ours/theirs/auto_merge（可选）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(WorktreeToolNameEnumConstants.WorktreeMerge, "Merge a source Worktree changes into a target Worktree", "worktree")]
    public async Task<ToolResult> WorktreeMergeAsync(
        [McpToolParameter("Source worktree path (the worktree whose changes will be merged)")] string source_worktree_path,
        [McpToolParameter("Target worktree path (the worktree to merge changes into)")] string target_worktree_path,
        [McpToolParameter("Merge strategy: fail, ours, theirs, auto_merge", Required = false)] string? strategy = null,
        CancellationToken cancellationToken = default) {
        var mergeStrategy = strategy?.ToLowerInvariant() switch {
            "ours" => WorktreeMergeStrategy.Ours,
            "theirs" => WorktreeMergeStrategy.Theirs,
            "auto_merge" => WorktreeMergeStrategy.AutoMerge,
            _ => WorktreeMergeStrategy.Fail
        };

        if (!_fs.DirectoryExists(source_worktree_path)) {
            return ToolResultBuilder.Error().WithText($"源 worktree 路径不存在: {source_worktree_path}").Build();
        }
        if (!_fs.DirectoryExists(target_worktree_path)) {
            return ToolResultBuilder.Error().WithText($"目标 worktree 路径不存在: {target_worktree_path}").Build();
        }

        var result = await _mergeService.MergeToTargetAsync(source_worktree_path, target_worktree_path, mergeStrategy, cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess) {
            var errorResponse = new System.Text.StringBuilder();
            errorResponse.AppendLine($"Merge failed: {result.Error}");
            if (result.ConflictFiles.Count > 0) {
                errorResponse.AppendLine("Conflicting files:");
                foreach (var file in result.ConflictFiles) {
                    errorResponse.AppendLine($"  - {file}");
                }
            }
            return ToolResultBuilder.Error().WithText(errorResponse.ToString()).Build();
        }

        var response = new System.Text.StringBuilder();
        response.AppendLine("Merge completed successfully");
        response.AppendLine($"Strategy: {result.StrategyUsed}");
        if (result.HadConflicts) {
            response.AppendLine("Conflicts were resolved automatically");
        }
        if (result.MergedFiles.Count > 0) {
            response.AppendLine($"Merged {result.MergedFiles.Count} files:");
            foreach (var file in result.MergedFiles) {
                response.AppendLine($"  + {file}");
            }
        }
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }
}