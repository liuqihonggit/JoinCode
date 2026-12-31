namespace Core.Agents.Worktree;

/// <summary>
/// Worktree 规范记录装配辅助 — 创建/恢复边界一次性把强类型字段写入 <see cref="WorktreeEntity"/>，
/// 之后上下文只携带 <see cref="ObjectId"/>，内部读取统一经 <see cref="EntityResolver"/> 解析记录。
/// </summary>
internal static class WorktreeCanonicalRecord {
    /// <summary>
    /// 确保当前上下文对应的规范记录存在并回填 <see cref="WorktreeCreateContext.WorktreeObjectId"/>。
    /// 恢复场景按路径复用已有活跃记录，避免重复创建同一 worktree 的规范记录。
    /// </summary>
    internal static WorktreeEntity Ensure(WorktreeCreateContext context) {
        if (!context.WorktreeObjectId.IsEmpty) {
            var byId = EntityResolver.Resolve<WorktreeEntity>(context.WorktreeObjectId);
            if (byId is not null) return byId;
        }

        var existing = WorktreeEntity.Registry.GetAll()
            .FirstOrDefault(w => w.Status != WorktreeEntityStatus.Removed && w.WorktreePath == context.WorktreePath);
        if (existing is not null) {
            context.WorktreeObjectId = existing.ObjectId;
            return existing;
        }

        GitBranchName? originalBranch = null;
        if (GitBranchName.TryParse(context.OriginalBranch, out var parsedBranch))
            originalBranch = parsedBranch;

        var created = new WorktreeEntity(
            context.WorktreePath,
            context.GitRoot,
            context.OriginalCwd,
            context.BranchName.IsEmpty ? null : context.BranchName,
            context.BaseCommitSha.IsEmpty ? null : context.BaseCommitSha,
            originalBranch,
            displayName: context.AgentId.Value);
        context.WorktreeObjectId = created.ObjectId;
        return created;
    }

    /// <summary>按 <see cref="ObjectId"/> 解析规范记录 — 内部读取路径、分支、提交的统一入口。</summary>
    internal static WorktreeEntity? Resolve(ObjectId worktreeObjectId)
        => worktreeObjectId.IsEmpty ? null : EntityResolver.Resolve<WorktreeEntity>(worktreeObjectId);

    /// <summary>将规范记录的强类型字段投影为持久化边界 DTO，不在 DTO 侧重复解析路径/分支/提交。</summary>
    internal static AgentWorktreeSession BuildSession(
        WorktreeEntity record,
        WorktreeCreateContext context,
        DateTime createdAt,
        bool existed,
        Duration? creationDuration,
        IReadOnlyList<string>? sparsePaths) {
        return new AgentWorktreeSession {
            AgentId = context.AgentId,
            OriginalCwd = record.OriginalCwd,
            WorktreePath = record.WorktreePath,
            BranchName = record.BranchName ?? context.BranchName,
            GitRootPath = record.GitRootPath,
            OriginalBranch = record.OriginalBranch?.Value,
            BaseCommitSha = record.BaseCommitSha,
            CreatedAt = createdAt,
            Existed = existed,
            CreationDurationMs = creationDuration?.TotalMilliseconds,
            SparsePaths = sparsePaths
        };
    }
}
