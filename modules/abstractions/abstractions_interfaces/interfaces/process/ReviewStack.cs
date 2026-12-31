namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 审查分支栈解析 — 对齐 Claude Code 2.1.352 <c>/code-review --stack</c>：
/// 沿当前分支的第一父提交链（first-parent）找出相邻的本地分支层，返回由浅到深（根基线分支 → 当前分支）的层名。
/// <para>只读：只走 git 只读子命令；只认本地分支（refs/heads），远端引用与 tag 不参与；
/// 非仓库 / detached HEAD / 读取失败一律返回空列表，由调用方降级成单分支审查。</para>
/// </summary>
public static class ReviewStack {
    /// <summary>分支栈最多回溯的层数（防御异常仓库的极深链）。</summary>
    public static int MaxLayers => 12;

    /// <summary>
    /// 解析当前分支所在的分支栈。
    /// </summary>
    /// <param name="git">git 命令执行器。</param>
    /// <param name="workingDirectory">仓库工作目录（空路径视为无法解析）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>由浅到深的分支层（首项为根基线分支，末项为当前分支）；无法解析时返回空列表。</returns>
    public static async Task<IReadOnlyList<string>> ResolveAsync(IGitCommandRunner git, DirectoryPath workingDirectory, CancellationToken ct = default) {
        if (git is null || workingDirectory.IsEmpty)
            return [];

        try {
            var current = await TryResolveCurrentAsync(git, workingDirectory, ct).ConfigureAwait(false);
            if (current is null)
                return [];

            var locals = await TryResolveLocalsAsync(git, workingDirectory, ct).ConfigureAwait(false);
            if (locals.Count == 0)
                return [];

            var log = await git.ExecuteAsync("log --first-parent -n 2000 --format=%D", workingDirectory, ct).ConfigureAwait(false);
            if (log.ExitCode != 0)
                return [];

            var baseName = await TryResolveBaseAsync(git, workingDirectory, locals, ct).ConfigureAwait(false);
            return Collect(log.Output, current, locals, baseName);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return [];
        }
    }

    /// <summary>
    /// 从 first-parent 提交日志的装饰（%D）里由新到旧收集本地分支层，遇基线分支即止；返回由浅到深（含当前分支）。
    /// </summary>
    /// <param name="log">git log --format=%D 的输出。</param>
    /// <param name="current">当前分支名。</param>
    /// <param name="locals">本地分支名集合。</param>
    /// <param name="baseName">根基线分支名（可空）。</param>
    /// <returns>由浅到深的分支层。</returns>
    private static IReadOnlyList<string> Collect(string log, string current, IReadOnlySet<string> locals, string? baseName) {
        var upward = new List<string>();
        var lines = log.Split('\n');
        // 第 0 行是当前分支 tip 所在提交：同提交上的其它分支名不是更早的层，整行跳过
        for (var i = 1; i < lines.Length; i++) {
            foreach (var name in ParseDecorations(lines[i].Trim())) {
                if (name == current || !locals.Contains(name) || upward.Contains(name, StringComparer.Ordinal))
                    continue;
                upward.Add(name);
                if (name == baseName)
                    return Finish(upward, current);
            }
            if (upward.Count >= MaxLayers)
                break;
        }
        return Finish(upward, current);
    }

    private static IReadOnlyList<string> Finish(List<string> upward, string current) {
        upward.Reverse();
        upward.Add(current);
        return upward;
    }

    private static async Task<string?> TryResolveCurrentAsync(IGitCommandRunner git, DirectoryPath cwd, CancellationToken ct) {
        var head = await git.ExecuteAsync("rev-parse --abbrev-ref HEAD", cwd, ct).ConfigureAwait(false);
        if (head.ExitCode != 0)
            return null;
        var name = head.Output.Trim();
        return name.Length == 0 || name == "HEAD" ? null : name;
    }

    private static async Task<HashSet<string>> TryResolveLocalsAsync(IGitCommandRunner git, DirectoryPath cwd, CancellationToken ct) {
        var refs = await git.ExecuteAsync("for-each-ref --format=%(refname:short) refs/heads", cwd, ct).ConfigureAwait(false);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (refs.ExitCode != 0)
            return names;
        foreach (var line in refs.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            names.Add(line);
        return names;
    }

    /// <summary>根分支：优先 origin/HEAD 指向的分支，其次本地 main / master。</summary>
    private static async Task<string?> TryResolveBaseAsync(IGitCommandRunner git, DirectoryPath cwd, IReadOnlySet<string> locals, CancellationToken ct) {
        try {
            var head = await git.ExecuteAsync("symbolic-ref --short refs/remotes/origin/HEAD", cwd, ct).ConfigureAwait(false);
            if (head.ExitCode == 0) {
                var trimmed = head.Output.Trim();
                var separator = trimmed.IndexOf('/');
                var name = separator >= 0 ? trimmed[(separator + 1)..] : trimmed;
                if (name.Length > 0 && locals.Contains(name))
                    return name;
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // 远端 HEAD 未设置按无根分支处理，继续走 main / master 兜底
        }
        if (locals.Contains("main"))
            return "main";
        if (locals.Contains("master"))
            return "master";
        return null;
    }

    /// <summary>解析 %D 装饰行里的分支显示名（剔除 HEAD 指针、tag 与空项）。</summary>
    private static IEnumerable<string> ParseDecorations(string line) {
        if (line.Length == 0)
            yield break;
        foreach (var raw in line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            var name = raw.StartsWith("HEAD -> ", StringComparison.Ordinal) ? raw["HEAD -> ".Length..] : raw;
            name = name.Trim();
            if (name.Length == 0 || name == "HEAD" || name.StartsWith("tag: ", StringComparison.Ordinal))
                continue;
            yield return name;
        }
    }
}
