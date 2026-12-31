
namespace JoinCode.ChatCommands;

/// <summary>
/// /worktree 命令 — 管理智能体 Git Worktree，支持 list/cleanup/remove/create/status 操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Worktree, Description = "管理智能体 Git Worktree", Usage = "/worktree [list|create|status|remove|cleanup] [options]", Category = ChatCommandCategory.Code, Examples = ["/worktree list", "/worktree status"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出全部 worktree, create=创建 worktree, status=查看指定 worktree 状态, remove=移除 worktree, cleanup=清理过期 worktree", Enum = new[] { "list", "create", "status", "remove", "cleanup" })]
[ChatCommandArg("options", Type = "string", Description = "操作参数: create 接分支名/路径，status/remove 接 worktree 名称或分支名")]
public sealed class WorktreeCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /worktree 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("子命令: list（默认）, status, create, remove, cleanup");
            return ChatCommandResult.Continue();
        }
        if (context.GetCommandServices().WorktreeService is not { } worktreeService) {
            if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}Worktree 服务未初始化{AnsiStyleEnumConstants.Reset}");
            }
            return ChatCommandResult.Continue();
        }

        var subCommand = args.Length > 0 ? ChatCommandBase.Unquote(args[0]).ToLowerInvariant() : "list";
        if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
            WriteSubCommandHelp(subCommand);
            return ChatCommandResult.Continue();
        }

        switch (subCommand) {
            case CrudActionEnumConstants.List:
            case CrudActionEnumConstants.Ls:
            if (RejectExtraArguments(args, 1, "用法: /worktree list")) break;
            await ListWorktreesAsync(context, worktreeService, args).ConfigureAwait(false);
            break;
            case "cleanup" or "clean":
            if (RejectExtraArguments(args, 1, "用法: /worktree cleanup")) break;
            await CleanupWorktreesAsync(context, worktreeService, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Delete:
            case CrudActionEnumConstants.Rm:
            case CrudActionEnumConstants.Remove:
            await RemoveWorktreeAsync(context, worktreeService, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Create:
            await CreateWorktreeAsync(context, worktreeService, args).ConfigureAwait(false);
            break;
            case "status":
            await ShowWorktreeStatusAsync(context, worktreeService, args).ConfigureAwait(false);
            break;
            default:
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知子命令: {subCommand}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
            break;
        }

        return ChatCommandResult.Continue();
    }

    private static void WriteSubCommandHelp(string subCommand) {
        if (subCommand == "status") {
            TerminalHelper.WriteLine("用法: /worktree status [agent-id]");
            return;
        }
        if (subCommand == "create") {
            TerminalHelper.WriteLine("用法: /worktree create <agent-id>");
            return;
        }
        if (subCommand is CrudActionEnumConstants.Delete or CrudActionEnumConstants.Rm or CrudActionEnumConstants.Remove) {
            TerminalHelper.WriteLine("用法: /worktree remove <agent-id> [--force]");
            return;
        }
        if (subCommand is "cleanup" or "clean") {
            TerminalHelper.WriteLine("用法: /worktree cleanup");
            return;
        }
        TerminalHelper.WriteLine("用法: /worktree list");
    }

    private async Task ListWorktreesAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, string[] args) {
        TerminalHelper.WriteLine("=== Worktree 列表 ===\n");

        var worktrees = await worktreeService.ListWorktreesAsync(null, context.CancellationToken).ConfigureAwait(false);
        var sessions = await worktreeService.GetAllSessionsAsync(context.CancellationToken).ConfigureAwait(false);

        if (worktrees.Count == 0) {
            // 「没有 worktree」和「git 不可用」是两码事：后者要给原因，
            // 否则用户看到「没有找到任何 worktree」会以为没建过（真机：git 不在 PATH 时就是这样）
            var cwd = context.GetCommandServices().FileSystem.GetCurrentDirectory();
            var gitRoot = await worktreeService.FindGitRootAsync(cwd, context.CancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(gitRoot)) {
                TerminalHelper.WriteLine($"当前目录不在 Git 仓库内（{cwd}），没有 worktree 可列");
            } else {
                TerminalHelper.WriteLine($"没有拿到 worktree 列表（{gitRoot}）— git 可能不可用，确认 git 在 PATH 中（/doctor 可检查环境）");
            }
            return;
        }

        var currentDir = context.GetCommandServices().FileSystem.GetCurrentDirectory();

        foreach (var worktreePath in worktrees) {
            // git worktree 清单用正斜杠，其他命令用平台分隔符 —— 归一后再比较，当前项才会带 *
            var normalizedWorktreePath = NormalizeSeparators(worktreePath);
            var isCurrent = normalizedWorktreePath.Equals(NormalizeSeparators(currentDir), StringComparison.OrdinalIgnoreCase);
            var session = sessions.FirstOrDefault(s => NormalizeSeparators(s.WorktreePath.Value).Equals(normalizedWorktreePath, StringComparison.OrdinalIgnoreCase));

            var prefix = isCurrent ? "* " : "  ";
            TerminalHelper.WriteLine($"{prefix}{worktreePath}");

            if (session is not null) {
                TerminalHelper.WriteLine($"    智能体: {session.AgentId}");
                TerminalHelper.WriteLine($"    分支: {session.BranchName.Value}");
                TerminalHelper.WriteLine($"    创建时间: {session.CreatedAt:yyyy-MM-dd HH:mm:ss}");
                if (session.Existed) {
                    TerminalHelper.WriteLine($"{TerminalColors.Warning}    [恢复现有]{AnsiStyleEnumConstants.Reset}");
                }
            }

            if (context.GetCommandServices().FileSystem.DirectoryExists(worktreePath)) {
                var hasChanges = await worktreeService.HasUncommittedChangesAsync(worktreePath, context.CancellationToken).ConfigureAwait(false);
                if (hasChanges) {
                    TerminalHelper.WriteLine($"{TerminalColors.Warning}    [有未提交更改]{AnsiStyleEnumConstants.Reset}");
                }
            }
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"总计: {worktrees.Count} 个 worktree");
    }

    private static string NormalizeSeparators(string path) =>
        Path.TrimEndingDirectorySeparator(path.Replace('\\', '/'));

    /// <summary>多余参数直接报错 — 静默忽略会让用户以为只读操作带了生效的过滤条件。</summary>
    private static bool RejectExtraArguments(string[] args, int consumed, string usage) {
        if (args.Length <= consumed) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[consumed..])}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine(usage);
        return true;
    }

    private async Task CleanupWorktreesAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, string[] args) {
        TerminalHelper.WriteLine("=== 清理过期 Worktree ===\n");

        var gitRoot = await worktreeService.FindGitRootAsync(context.GetCommandServices().FileSystem.GetCurrentDirectory()).ConfigureAwait(false);
        if (string.IsNullOrEmpty(gitRoot)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到 Git 仓库根目录{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var worktreesDir = WorkflowConstants.Paths.GetProjectWorktreesDir(gitRoot);
        var fs = context.GetCommandServices().FileSystem;
        if (!fs.DirectoryExists(worktreesDir)) {
            TerminalHelper.WriteLine("没有 worktree 需要清理");
            return;
        }

        var entries = fs.GetDirectories(worktreesDir, "*", SearchOption.TopDirectoryOnly);
        var staleWorktrees = new List<string>();

        foreach (var entry in entries) {
            var dirName = Path.GetFileName(entry);
            if (dirName.StartsWith("agent-")) {
                var lastWrite = fs.GetDirectoryLastWriteTimeUtc(entry);
                var daysOld = (DateTime.UtcNow - lastWrite).TotalDays;

                if (daysOld > 7) {
                    staleWorktrees.Add(entry);
                }
            }
        }

        if (staleWorktrees.Count == 0) {
            TerminalHelper.WriteLine("没有过期的 worktree 需要清理");
            return;
        }

        TerminalHelper.WriteLine($"发现 {staleWorktrees.Count} 个过期 worktree:");
        foreach (var wt in staleWorktrees) {
            TerminalHelper.WriteLine($"  - {wt}");
        }

        if (!(context.Confirm?.Invoke("\n确认清理这些 worktree 吗？") ?? false)) {
            TerminalHelper.WriteLine("已取消清理");
            return;
        }

        var options = new WorktreeOptions { StaleTimeout = FeatureFlagCatalog.GetTimeSpan("WorktreeCommand.StaleTimeoutMs") };
        var cleanedCount = await worktreeService.CleanupStaleWorktreesAsync(options, context.CancellationToken).ConfigureAwait(false);

        TerminalHelper.WriteLine($"{TerminalColors.Success}\n成功清理 {cleanedCount} 个过期 worktree{AnsiStyleEnumConstants.Reset}");
    }

    private async Task RemoveWorktreeAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}请指定要移除的 Agent ID{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /worktree remove <agent-id> [--force]");
            return;
        }

        var agentId = args[1];
        if (agentId.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {agentId}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /worktree remove <agent-id> [--force]");
            return;
        }

        // 只认 --force/-f；其余多余 token 报错，避免 /worktree remove id --forc 静默按非强制执行
        var unknown = args.Skip(2)
            .Where(a => a is not (JccCliArgEnumConstants.Force or JccCliArgEnumConstants.ForceAlias__f))
            .ToArray();
        if (unknown.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', unknown)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /worktree remove <agent-id> [--force]");
            return;
        }

        var force = args.Contains(JccCliArgEnumConstants.Force) || args.Contains(JccCliArgEnumConstants.ForceAlias__f);

        TerminalHelper.WriteLine("=== 移除 Worktree ===");
        TerminalHelper.WriteLine($"智能体: {agentId}");
        TerminalHelper.WriteLine($"强制模式: {(force ? "是" : "否")}\n");

        var session = await worktreeService.GetSessionAsync(AgentId.From(agentId)).ConfigureAwait(false);
        if (session is null) {
            if (await TryRemoveUnrecordedWorktreeAsync(context, worktreeService, AgentId.From(agentId)).ConfigureAwait(false)) {
                return;
            }

            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到智能体 '{agentId}' 的 worktree{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (!force && await worktreeService.HasUncommittedChangesAsync(session.WorktreePath.Value, context.CancellationToken).ConfigureAwait(false)) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}该 worktree 有未提交的更改{AnsiStyleEnumConstants.Reset}");
            if (!(context.Confirm?.Invoke("是否强制移除？") ?? false)) {
                TerminalHelper.WriteLine("已取消移除");
                return;
            }
            force = true;
        }

        var result = await worktreeService.RemoveAgentWorktreeAsync(AgentId.From(agentId), force, context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}成功移除 worktree{(result.Forced ? " (强制)" : "")}{AnsiStyleEnumConstants.Reset}");
        } else if (!string.IsNullOrEmpty(result.BlockReason)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}无法移除: {result.BlockReason}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("使用 --force 强制移除");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}移除失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    /// <summary>
    /// 尝试移除未记录的 worktree 目录；返回 true 表示已移除并应直接返回，false 表示未处理。
    /// </summary>
    private async Task<bool> TryRemoveUnrecordedWorktreeAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, AgentId agentId) {
        var gitRoot = await worktreeService.FindGitRootAsync(context.GetCommandServices().FileSystem.GetCurrentDirectory()).ConfigureAwait(false);
        if (string.IsNullOrEmpty(gitRoot)) return false;

        var worktreePath = AgentWorktreeSession.GenerateWorktreePath(gitRoot, agentId);
        if (!context.GetCommandServices().FileSystem.DirectoryExists(worktreePath)) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Warning}找到未记录的 worktree 目录: {worktreePath}{AnsiStyleEnumConstants.Reset}");
        if (!(context.Confirm?.Invoke("是否强制移除？") ?? false)) return false;

        // 兜底清理:session 不存在(未记录的 worktree),直接删除目录。
        // 注意:可能残留 .git/worktrees/ 元数据和分支引用,建议后续执行 `git worktree prune`。
        context.GetCommandServices().FileSystem.DeleteDirectory(worktreePath, true);
        TerminalHelper.WriteLine($"{TerminalColors.Success}已移除 worktree 目录{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    private async Task CreateWorktreeAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}请指定 Agent ID{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /worktree create <agent-id>");
            return;
        }

        var agentId = args[1];
        if (agentId.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {agentId}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /worktree create <agent-id>");
            return;
        }
        if (RejectExtraArguments(args, 2, "用法: /worktree create <agent-id>")) return;

        TerminalHelper.WriteLine("=== 创建 Worktree ===");
        TerminalHelper.WriteLine($"智能体: {agentId}\n");

        var result = await worktreeService.CreateAgentWorktreeAsync(AgentId.From(agentId), null, null, context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            var session = result.Session
                ?? throw new InvalidOperationException("worktree 创建成功但缺少会话信息");
            if (result.Existed) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}恢复现有 worktree:{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine($"{TerminalColors.Success}成功创建 worktree:{AnsiStyleEnumConstants.Reset}");
            }

            TerminalHelper.WriteLine($"  路径: {session.WorktreePath}");
            TerminalHelper.WriteLine($"  分支: {session.BranchName.Value}");
            TerminalHelper.WriteLine($"  Git根: {session.GitRootPath}");

            if (session.CreationDurationMs.HasValue) {
                TerminalHelper.WriteLine($"  耗时: {session.CreationDurationMs}ms");
            }
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}创建失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private async Task ShowWorktreeStatusAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, string[] args) {
        var agentId = args.Length > 1 ? args[1] : null;
        if (agentId is not null && agentId.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {agentId}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /worktree status [agent-id]");
            return;
        }
        if (RejectExtraArguments(args, 2, "用法: /worktree status [agent-id]")) return;

        TerminalHelper.WriteLine("=== Worktree 状态 ===\n");

        if (!string.IsNullOrEmpty(agentId)) {
            var session = await worktreeService.GetSessionAsync(AgentId.From(agentId)).ConfigureAwait(false);
            if (session is null) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未找到智能体 '{agentId}' 的 worktree{AnsiStyleEnumConstants.Reset}");
                return;
            }

            await ShowSessionStatusAsync(context, worktreeService, session).ConfigureAwait(false);
        } else {
            var sessions = await worktreeService.GetAllSessionsAsync(context.CancellationToken).ConfigureAwait(false);
            if (!sessions.Any()) {
                TerminalHelper.WriteLine("没有活动的 worktree 会话");
                return;
            }

            foreach (var session in sessions) {
                TerminalHelper.WriteLine($"[{session.AgentId}]");
                await ShowSessionStatusAsync(context, worktreeService, session).ConfigureAwait(false);
                TerminalHelper.NewLine();
            }
        }
    }

    private async Task ShowSessionStatusAsync(ChatCommandContext context, IAgentWorktreeService worktreeService, AgentWorktreeSession session) {
        TerminalHelper.WriteLine($"  Worktree: {session.WorktreePath}");
        TerminalHelper.WriteLine($"  分支: {session.BranchName.Value}");
        TerminalHelper.WriteLine($"  原始目录: {session.OriginalCwd}");
        TerminalHelper.WriteLine($"  创建时间: {session.CreatedAt:yyyy-MM-dd HH:mm:ss}");

        if (context.GetCommandServices().FileSystem.DirectoryExists(session.WorktreePath.Value)) {
            var hasChanges = await worktreeService.HasUncommittedChangesAsync(session.WorktreePath.Value, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"  未提交更改: {(hasChanges ? "是" : "否")}");

            var hasUnpushed = await worktreeService.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha?.Value, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"  未推送提交: {(hasUnpushed ? "是" : "否")}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}  [目录不存在]{AnsiStyleEnumConstants.Reset}");
        }
    }
}