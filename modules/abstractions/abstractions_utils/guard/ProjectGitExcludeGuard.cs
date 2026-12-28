namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 项目足迹守卫 — 把项目本地状态目录（<c>.jcc/</c>）幂等写入 git 本地 <c>info/exclude</c>。
/// <para>
/// 只写 git common dir 的 <c>info/exclude</c>：不改用户 <c>.gitignore</c>（避免产生新的已跟踪变更）、
/// 不安装 git hook、不改 git 配置；非 git 目录或任何读取/写入异常静默跳过（fail-soft），
/// 永不阻断会话或提交。ADR 0258。
/// </para>
/// </summary>
public static class ProjectGitExcludeGuard {
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// 确保工作目录对应的项目本地 <c>.jcc/</c> 已被所在 git 仓库的本地排除文件忽略。
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="workingDirectory">目标工作目录；null 时使用 <paramref name="fs"/> 的当前目录</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>本次调用是否修改了 <c>info/exclude</c>（已存在条目、非 git 目录或失败时返回 false）</returns>
    public static async Task<bool> EnsureExcludedAsync(
        IFileSystem fs, string? workingDirectory = null, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(fs);
        try {
            var rawDir = fs.GetCurrentDirectory();
            if (!string.IsNullOrWhiteSpace(workingDirectory)) rawDir = workingDirectory;
            var startDir = fs.GetFullPath(rawDir);
            var (repoRoot, commonGitDir) = await FindRepositoryAsync(fs, startDir, cancellationToken).ConfigureAwait(false);
            if (repoRoot is null || commonGitDir is null) return false;

            var relative = System.IO.Path.GetRelativePath(repoRoot, startDir);
            if (relative.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(relative)) return false;

            var prefix = relative is "." or "" ? "/" : "/" + relative.Replace('\\', '/').TrimEnd('/') + "/";
            var entry = $"{prefix}{AppDataConstants.Paths.ProjectConfigFolderName}/";

            var infoDir = System.IO.Path.Combine(commonGitDir, "info");
            var excludePath = System.IO.Path.Combine(infoDir, "exclude");
            if (!fs.DirectoryExists(infoDir)) fs.CreateDirectory(infoDir);

            var existing = fs.FileExists(excludePath)
                ? await fs.ReadAllTextAsync(excludePath, cancellationToken).ConfigureAwait(false)
                : string.Empty;
            var lines = existing.Replace("\r\n", "\n").Split('\n');
            if (lines.Any(line => string.Equals(line.Trim(), entry, StringComparison.Ordinal))) return false;

            var builder = new StringBuilder(existing);
            if (existing.Length > 0 && !existing.EndsWith('\n')) builder.Append('\n');
            builder.Append(entry).Append('\n');
            await fs.WriteAllTextAsync(excludePath, builder.ToString(), Utf8NoBom, cancellationToken).ConfigureAwait(false);
            return true;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return false;
        }
    }

    /// <summary>向上定位最近的 git 仓库根与 common git dir（兼容 .git 目录与 linked worktree 的 gitdir/commondir 指针）。</summary>
    private static async Task<(string? RepoRoot, string? CommonGitDir)> FindRepositoryAsync(
        IFileSystem fs, string startDir, CancellationToken cancellationToken) {
        var dir = startDir;
        while (!string.IsNullOrEmpty(dir)) {
            var dotGit = System.IO.Path.Combine(dir, ".git");
            if (fs.DirectoryExists(dotGit)) return (dir, dotGit);
            if (fs.FileExists(dotGit)) {
                var gitDir = await ResolveGitDirPointerAsync(fs, dotGit, dir, cancellationToken).ConfigureAwait(false);
                if (gitDir is null) return (null, null);
                return (dir, await ResolveCommonGitDirAsync(fs, gitDir, cancellationToken).ConfigureAwait(false));
            }
            var parent = fs.GetParentPath(dir);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, dir, StringComparison.Ordinal)) break;
            dir = parent;
        }
        return (null, null);
    }

    /// <summary>解析 linked worktree 的 <c>.git</c> 文件（<c>gitdir: &lt;path&gt;</c>）。</summary>
    private static async Task<string?> ResolveGitDirPointerAsync(
        IFileSystem fs, string dotGitFile, string repoDir, CancellationToken cancellationToken) {
        string text;
        try {
            text = await fs.ReadAllTextAsync(dotGitFile, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return null;
        }
        var firstLine = text.Split('\n', 2)[0].Trim();
        const string marker = "gitdir:";
        if (!firstLine.StartsWith(marker, StringComparison.OrdinalIgnoreCase)) return null;
        var pointer = firstLine[marker.Length..].Trim();
        if (pointer.Length == 0) return null;
        return System.IO.Path.IsPathRooted(pointer)
            ? System.IO.Path.GetFullPath(pointer)
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(repoDir, pointer));
    }

    /// <summary>读取 worktree gitdir 下的 <c>commondir</c> 指针；不存在时即返回 gitDir 本身。</summary>
    private static async Task<string> ResolveCommonGitDirAsync(
        IFileSystem fs, string gitDir, CancellationToken cancellationToken) {
        var commonFile = System.IO.Path.Combine(gitDir, "commondir");
        if (!fs.FileExists(commonFile)) return gitDir;
        string raw;
        try {
            raw = (await fs.ReadAllTextAsync(commonFile, cancellationToken).ConfigureAwait(false)).Trim();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return gitDir;
        }
        if (raw.Length == 0) return gitDir;
        return System.IO.Path.IsPathRooted(raw) ? System.IO.Path.GetFullPath(raw) : System.IO.Path.GetFullPath(System.IO.Path.Combine(gitDir, raw));
    }
}