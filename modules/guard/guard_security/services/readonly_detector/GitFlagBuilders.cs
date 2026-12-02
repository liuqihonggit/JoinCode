namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Git 命令的安全标志构建器 — 所有标志数据来自内嵌 <c>resources/guard/git_flags.yml</c>（加载器 <see cref="GitFlagData"/>）。
/// <para>此处只保留委托与危险回调解释逻辑；标志增删改一律改 yml。</para>
/// </summary>
internal static class GitFlagBuilders {

    /// <summary>git diff 安全标志 — 委托 <c>resources/guard/git_flags.yml</c>。</summary>
    internal static FrozenDictionary<string, FlagArgType> BuildGitDiffSafeFlags() =>
        GitFlagData.Default.Get("git diff");

    /// <summary>
    /// git log 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git log"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git log&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitLogSafeFlags() =>
        GitFlagData.Default.Get("git log");

    /// <summary>
    /// git show 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git show"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git show&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitShowSafeFlags() =>
        GitFlagData.Default.Get("git show");

    /// <summary>
    /// git shortlog 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git shortlog"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git shortlog&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitShortlogSafeFlags() =>
        GitFlagData.Default.Get("git shortlog");

    /// <summary>
    /// git reflog 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git reflog"]
    /// AdditionalDangerousCallback: 阻止 expire/delete/exists 子命令
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git reflog&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitReflogSafeFlags() =>
        GitFlagData.Default.Get("git reflog");

    /// <summary>
    /// git stash list 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git stash list"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git stash list&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitStashListSafeFlags() =>
        GitFlagData.Default.Get("git stash list");

    /// <summary>
    /// git ls-remote 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git ls-remote"]
    /// 故意排除 --server-option/-o
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git ls-remote&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitLsRemoteSafeFlags() =>
        GitFlagData.Default.Get("git ls-remote");

    /// <summary>
    /// git status 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git status"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git status&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitStatusSafeFlags() =>
        GitFlagData.Default.Get("git status");

    /// <summary>
    /// git blame 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git blame"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git blame&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitBlameSafeFlags() =>
        GitFlagData.Default.Get("git blame");

    /// <summary>
    /// git ls-files 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git ls-files"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git ls-files&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitLsFilesSafeFlags() =>
        GitFlagData.Default.Get("git ls-files");

    /// <summary>
    /// git config --get 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git config --get"]
    /// 三词键注册，仅允许读取模式
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git config --get&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitConfigGetSafeFlags() =>
        GitFlagData.Default.Get("git config --get");

    /// <summary>
    /// git remote show 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git remote show"]
    /// AdditionalDangerousCallback: 位置参数必须是字母数字远程名
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git remote show&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitRemoteShowSafeFlags() =>
        GitFlagData.Default.Get("git remote show");

    /// <summary>
    /// git remote 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git remote"]
    /// AdditionalDangerousCallback: 仅允许裸命令或 -v/--verbose
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git remote&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitRemoteSafeFlags() =>
        GitFlagData.Default.Get("git remote");

    /// <summary>
    /// git merge-base 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git merge-base"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git merge-base&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitMergeBaseSafeFlags() =>
        GitFlagData.Default.Get("git merge-base");

    /// <summary>
    /// git rev-parse 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git rev-parse"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git rev-parse&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitRevParseSafeFlags() =>
        GitFlagData.Default.Get("git rev-parse");

    /// <summary>
    /// git rev-list 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git rev-list"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git rev-list&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitRevListSafeFlags() =>
        GitFlagData.Default.Get("git rev-list");

    /// <summary>
    /// git describe 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git describe"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git describe&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitDescribeSafeFlags() =>
        GitFlagData.Default.Get("git describe");

    /// <summary>
    /// git cat-file 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git cat-file"]
    /// 故意排除 --batch（从 stdin 读取，可管道转储敏感对象）
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git cat-file&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitCatFileSafeFlags() =>
        GitFlagData.Default.Get("git cat-file");

    /// <summary>
    /// git for-each-ref 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git for-each-ref"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git for-each-ref&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitForEachRefSafeFlags() =>
        GitFlagData.Default.Get("git for-each-ref");

    /// <summary>
    /// git grep 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git grep"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git grep&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitGrepSafeFlags() =>
        GitFlagData.Default.Get("git grep");

    /// <summary>
    /// git stash show 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git stash show"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git stash show&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitStashShowSafeFlags() =>
        GitFlagData.Default.Get("git stash show");

    /// <summary>
    /// git worktree list 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git worktree list"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git worktree list&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitWorktreeListSafeFlags() =>
        GitFlagData.Default.Get("git worktree list");

    /// <summary>
    /// git tag 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git tag"]
    /// AdditionalDangerousCallback: 阻止位置参数创建标签（仅允许 -l/--list 后的位置参数）
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git tag&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitTagSafeFlags() =>
        GitFlagData.Default.Get("git tag");

    /// <summary>
    /// git branch 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git branch"]
    /// AdditionalDangerousCallback: 阻止位置参数创建分支（仅允许列表模式）
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git branch&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitBranchSafeFlags() =>
        GitFlagData.Default.Get("git branch");

    /// <summary>
    /// git cherry-pick 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git cherry-pick"]
    /// 仅允许 --no-commit 预览模式和安全操作标志
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git cherry-pick&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitCherryPickSafeFlags() =>
        GitFlagData.Default.Get("git cherry-pick");

    /// <summary>
    /// git whatchanged 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git whatchanged"]
    /// 与 git log 相同的标志组
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git whatchanged&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitWhatchangedSafeFlags() =>
        GitFlagData.Default.Get("git whatchanged");

    /// <summary>
    /// git show-branch 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git show-branch"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git show-branch&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitShowBranchSafeFlags() =>
        GitFlagData.Default.Get("git show-branch");

    /// <summary>
    /// git verify-pack 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git verify-pack"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git verify-pack&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitVerifyPackSafeFlags() =>
        GitFlagData.Default.Get("git verify-pack");

    /// <summary>
    /// git annotate 安全标志 — 与 git blame 相同
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git annotate&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitAnnotateSafeFlags() =>
        GitFlagData.Default.Get("git annotate");

    /// <summary>
    /// git name-rev 安全标志 — 对齐 TS GIT_READ_ONLY_COMMANDS["git name-rev"]
    /// </summary>
    /// <remarks>标志数据来自 <c>resources/guard/git_flags.yml</c> 的 <c>commands.&quot;git name-rev&quot;</c>。</remarks>
    internal static FrozenDictionary<string, FlagArgType> BuildGitNameRevSafeFlags() =>
        GitFlagData.Default.Get("git name-rev");
#region Git 危险回调

    /// <summary>
    /// git reflog 危险回调 — 阻止 expire/delete/exists 子命令（写入 .git/logs/**）
    /// </summary>
    internal static bool CheckGitReflogDangerous(string command, IReadOnlyList<string> args) {
        return args.Count > 0 &&
            (args[0].Equals("expire", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("delete", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("exists", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// git remote show 危险回调 — 位置参数必须是字母数字远程名
    /// </summary>

    internal static bool CheckGitRemoteShowDangerous(string command, IReadOnlyList<string> args) {
        string? firstPositionArg = null;
        var positionArgCount = 0;
        foreach (var a in args) {
            if (!a.StartsWith('-')) {
                positionArgCount++;
                if (positionArgCount == 1) firstPositionArg = a;
                else break;
            }
        }
        if (positionArgCount != 1 || firstPositionArg is null) return true;
        return !Regex.IsMatch(firstPositionArg, @"^[a-zA-Z0-9_-]+$");
    }

    /// <summary>
    /// git remote 危险回调 — 仅允许裸命令或 -v/--verbose，阻止任何位置参数
    /// </summary>
    internal static bool CheckGitRemoteDangerous(string command, IReadOnlyList<string> args) {
        return args.Any(a => !a.StartsWith('-'));
    }

    /// <summary>
    /// git tag 危险回调 — 阻止位置参数创建标签（仅允许 -l/--list 后的位置参数）
    /// </summary>
    internal static bool CheckGitTagDangerous(string command, IReadOnlyList<string> args) {
        var hasList = args.Any(a => a.Equals("-l", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--list", StringComparison.OrdinalIgnoreCase));
        if (!hasList) {
            if (args.Any(a => !a.StartsWith('-'))) return true;
        }
        return false;
    }

    /// <summary>
    /// git branch 危险回调 — 阻止位置参数创建分支（仅允许列表模式）
    /// </summary>
    internal static bool CheckGitBranchDangerous(string command, IReadOnlyList<string> args) {
        var hasList = args.Any(a => a.Equals("-l", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--list", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("-a", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--all", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("-r", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--remotes", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--show-current", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--contains", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--no-contains", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--merged", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--no-merged", StringComparison.OrdinalIgnoreCase));
        if (!hasList) {
            if (args.Any(a => !a.StartsWith('-'))) return true;
        }
        return false;
    }

    #endregion
}
